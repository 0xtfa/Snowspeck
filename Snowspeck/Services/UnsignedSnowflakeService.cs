// Copyright (c) 2025 Tiago Ferreira Alves. Licensed under the MIT License.
using Microsoft.Extensions.Options;
using Snowspeck.Metadata;

namespace Snowspeck.Services;

/// <summary>
/// Generates Snowflake IDs as unsigned 64-bit integers (<see cref="ulong"/>). This class is thread-safe.
/// </summary>
/// <remarks>
/// With the default layout, IDs are increasing for about 139 years after <see cref="SnowflakeOptions.Epoch"/>, because
/// the timestamp can also use the bit that is reserved for the sign in <see cref="SignedSnowflakeService"/>.
/// A custom layout uses at most 63 bits, like signed IDs, and lasts 2^<see cref="SnowflakeLayout.TimestampBits"/>
/// milliseconds after the epoch.
/// </remarks>
public sealed class UnsignedSnowflakeService : SnowflakeServiceBase<ulong>
{
    /// <summary>
    /// Initializes a generator from options configured through dependency injection.
    /// </summary>
    /// <param name="options">The generator options.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">An option is outside its valid range.</exception>
    public UnsignedSnowflakeService(IOptions<SnowflakeOptions> options)
        : base((options ?? throw new ArgumentNullException(nameof(options))).Value) { }

    /// <summary>
    /// Initializes a generator with the given options.
    /// </summary>
    /// <param name="options">The generator options.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">An option is outside its valid range.</exception>
    public UnsignedSnowflakeService(SnowflakeOptions options)
        : base(options) { }

    /// <summary>
    /// Initializes a generator with the given options that reads the current time from <paramref name="timeProvider"/>.
    /// </summary>
    /// <param name="options">The generator options.</param>
    /// <param name="timeProvider">
    /// The source of the current time. Pass a fake <see cref="TimeProvider"/> to control generated timestamps in tests.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> or <paramref name="timeProvider"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">An option is outside its valid range.</exception>
    public UnsignedSnowflakeService(SnowflakeOptions options, TimeProvider timeProvider)
        : base(options, timeProvider) { }

    /// <inheritdoc />
    protected override bool SupportsCustomLayouts => true;

    /// <inheritdoc />
    protected override ulong ComposeId(long timestamp, short datacenterId, short workerId, long sequence)
    {
        SnowflakeLayout layout = Layout;
        return ((ulong)timestamp << layout.TimestampShift) | ((ulong)datacenterId << layout.DatacenterShift)
                                                           | ((ulong)workerId << layout.WorkerShift)
                                                           | (ulong)sequence;
    }

    /// <inheritdoc />
    protected override SnowflakeMetadata ParseId(ulong id, long epoch)
    {
        SnowflakeLayout layout = Layout;
        long sequence = (long)(id & (ulong)layout.SequenceMask);
        short workerId = (short)((id >> layout.WorkerShift) & (ulong)layout.WorkerMask);
        short datacenterId = (short)((id >> layout.DatacenterShift) & (ulong)layout.DatacenterMask);
        long timestamp = (long)(id >> layout.TimestampShift) + epoch;

        return new SnowflakeMetadata(timestamp, datacenterId, workerId, sequence);
    }
}
