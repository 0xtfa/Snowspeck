// Copyright (c) 2025 Tiago Ferreira Alves. Licensed under the MIT License.
namespace Snowspeck;

/// <summary>
/// The bit layout of a generator's IDs, resolved and validated from <see cref="SnowflakeOptions"/>.
/// </summary>
/// <remarks>
/// IDs use the layout <c>[timestamp offset][datacenter][worker][sequence]</c>, from the most to the least
/// significant bit. Derived generators read this through <c>SnowflakeServiceBase&lt;TId&gt;.Layout</c>.
/// </remarks>
public sealed class SnowflakeLayout
{
    /// <summary>The largest number of bits an ID may use, for both signed and unsigned IDs.</summary>
    public const int MaxTotalBits = 63;

    /// <summary>The largest number of bits for the worker or datacenter identifier, which are <see cref="short"/> values.</summary>
    public const int MaxIdBits = 15;

    internal const int DefaultSequenceBits = 12;
    internal const int DefaultWorkerBits = 5;
    internal const int DefaultDatacenterBits = 5;

    private SnowflakeLayout(int sequenceBits, int workerBits, int datacenterBits, int? timestampBits)
    {
        SequenceBits = sequenceBits;
        WorkerBits = workerBits;
        DatacenterBits = datacenterBits;
        TimestampBits = timestampBits;

        WorkerShift = sequenceBits;
        DatacenterShift = sequenceBits + workerBits;
        TimestampShift = sequenceBits + workerBits + datacenterBits;

        SequenceMask = (1L << sequenceBits) - 1;
        WorkerMask = (1L << workerBits) - 1;
        DatacenterMask = (1L << datacenterBits) - 1;
        MaxTimestampOffset = timestampBits is int bits ? (1L << bits) - 1 : null;

        HasDefaultPositions = sequenceBits == DefaultSequenceBits
                              && workerBits == DefaultWorkerBits
                              && datacenterBits == DefaultDatacenterBits;
    }

    /// <summary>The number of bits used for the per-millisecond sequence.</summary>
    public int SequenceBits { get; }

    /// <summary>The number of bits used for the worker identifier.</summary>
    public int WorkerBits { get; }

    /// <summary>The number of bits used for the datacenter identifier.</summary>
    public int DatacenterBits { get; }

    /// <summary>
    /// The number of bits used for the timestamp offset, or <see langword="null"/> for the default layout without
    /// <see cref="SnowflakeOptions.TimestampBits"/>, whose timestamp uses every remaining bit of the ID, as in Snowspeck 1.1
    /// and earlier.
    /// </summary>
    public int? TimestampBits { get; }

    /// <summary>The bit position of the worker identifier.</summary>
    public int WorkerShift { get; }

    /// <summary>The bit position of the datacenter identifier.</summary>
    public int DatacenterShift { get; }

    /// <summary>The bit position of the timestamp offset.</summary>
    public int TimestampShift { get; }

    /// <summary>The mask that extracts the sequence from an ID. It is also the largest sequence number.</summary>
    public long SequenceMask { get; }

    /// <summary>The mask for a shifted-down worker identifier. It is also the largest worker identifier.</summary>
    public long WorkerMask { get; }

    /// <summary>The mask for a shifted-down datacenter identifier. It is also the largest datacenter identifier.</summary>
    public long DatacenterMask { get; }

    /// <summary>
    /// The largest timestamp offset, in milliseconds after the epoch, that fits the layout, or <see langword="null"/>
    /// when <see cref="TimestampBits"/> is <see langword="null"/>.
    /// </summary>
    public long? MaxTimestampOffset { get; }

    /// <summary>
    /// Whether the sequence, worker and datacenter fields have their default sizes (12, 5 and 5 bits), so they sit at
    /// the positions that the protected constants of <c>SnowflakeServiceBase&lt;TId&gt;</c> describe.
    /// </summary>
    public bool HasDefaultPositions { get; }

    /// <summary>
    /// Resolves and validates the layout that <paramref name="options"/> describes.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">A size is out of range, or the sizes add up to more than 63 bits.</exception>
    internal static SnowflakeLayout From(SnowflakeOptions options)
    {
        int sequenceBits = options.SequenceBits;
        int workerBits = options.WorkerBits;
        int datacenterBits = options.DatacenterBits;
        int? timestampBits = options.TimestampBits;

        if (sequenceBits < 0 || sequenceBits > MaxTotalBits - 1)
            throw new ArgumentOutOfRangeException(
                nameof(options.SequenceBits), $"SequenceBits must be between 0 and {MaxTotalBits - 1}.");

        if (workerBits < 0 || workerBits > MaxIdBits)
            throw new ArgumentOutOfRangeException(
                nameof(options.WorkerBits), $"WorkerBits must be between 0 and {MaxIdBits}.");

        if (datacenterBits < 0 || datacenterBits > MaxIdBits)
            throw new ArgumentOutOfRangeException(
                nameof(options.DatacenterBits), $"DatacenterBits must be between 0 and {MaxIdBits}.");

        int fieldBits = sequenceBits + workerBits + datacenterBits;

        if (timestampBits is int bits)
        {
            if (bits < 1 || bits > MaxTotalBits)
                throw new ArgumentOutOfRangeException(
                    nameof(options.TimestampBits), $"TimestampBits must be between 1 and {MaxTotalBits}, or null.");

            if (fieldBits + bits > MaxTotalBits)
                throw new ArgumentOutOfRangeException(
                    nameof(options.TimestampBits),
                    $"The layout uses {fieldBits + bits} bits ({bits} timestamp + {datacenterBits} datacenter + " +
                    $"{workerBits} worker + {sequenceBits} sequence), but an ID has at most {MaxTotalBits}.");
        }
        else if (fieldBits >= MaxTotalBits)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options.SequenceBits),
                $"The datacenter, worker and sequence fields use {fieldBits} bits, which leaves no bits for the " +
                $"timestamp in a {MaxTotalBits}-bit ID.");
        }

        bool isDefault = sequenceBits == DefaultSequenceBits
                         && workerBits == DefaultWorkerBits
                         && datacenterBits == DefaultDatacenterBits;

        // The default layout keeps its 1.x behavior exactly: no timestamp limit. A custom layout always gets one,
        // so a timestamp that outgrows it fails loudly instead of corrupting IDs (for example, past 2^53 for JavaScript).
        if (timestampBits is null && !isDefault)
            timestampBits = MaxTotalBits - fieldBits;

        return new SnowflakeLayout(sequenceBits, workerBits, datacenterBits, timestampBits);
    }
}
