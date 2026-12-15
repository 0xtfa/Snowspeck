// Copyright (c) 2025 Tiago Ferreira Alves. Licensed under the MIT License.
namespace Snowspeck;

/// <summary>
/// Configuration options for the Snowflake ID generator.
/// </summary>
public class SnowflakeOptions
{
    /// <summary>
    /// The custom epoch (in Unix time milliseconds) from which IDs are calculated.
    /// Default: 1735689600000 = Jan 1, 2025 UTC.
    /// This reduces the number of bits needed to store the timestamp.
    /// </summary>
    /// <remarks>
    /// With the default layout, the timestamp covers about 69 years after the epoch for signed IDs (139 for unsigned).
    /// The epoch must not be in the future,
    /// and it must never change once IDs have been issued, or new IDs may collide with old ones.
    /// </remarks>
    public long Epoch { get; set; } = 1735689600000L;

    /// <summary>
    /// A unique identifier for the datacenter: 0–31 with the default 5-bit <see cref="DatacenterBits"/>,
    /// and 0 to 2^<see cref="DatacenterBits"/> − 1 in general.
    /// Used to distinguish groups of workers across different locations.
    /// </summary>
    public short DatacenterId { get; set; }

    /// <summary>
    /// A unique identifier for the worker: 0–31 with the default 5-bit <see cref="WorkerBits"/>,
    /// and 0 to 2^<see cref="WorkerBits"/> − 1 in general.
    /// Represents the individual process/machine inside a datacenter.
    /// Must be unique per datacenter.
    /// </summary>
    public short WorkerId { get; set; }

    /// <summary>
    /// The number of bits for the per-millisecond sequence, from 0 to 62. A generator issues up to
    /// 2^<see cref="SequenceBits"/> IDs per millisecond and then waits for the next one.
    /// Default: 12 (4096 IDs per millisecond).
    /// </summary>
    /// <remarks>
    /// Never change the layout once IDs have been issued: IDs from different layouts can collide and do not decode
    /// correctly with each other's settings.
    /// </remarks>
    public int SequenceBits { get; set; } = SnowflakeLayout.DefaultSequenceBits;

    /// <summary>
    /// The number of bits for <see cref="WorkerId"/>, from 0 to 15. Default: 5 (worker IDs 0–31).
    /// </summary>
    /// <remarks>
    /// Never change the layout once IDs have been issued: IDs from different layouts can collide and do not decode
    /// correctly with each other's settings.
    /// </remarks>
    public int WorkerBits { get; set; } = SnowflakeLayout.DefaultWorkerBits;

    /// <summary>
    /// The number of bits for <see cref="DatacenterId"/>, from 0 to 15. Default: 5 (datacenter IDs 0–31).
    /// </summary>
    /// <remarks>
    /// Never change the layout once IDs have been issued: IDs from different layouts can collide and do not decode
    /// correctly with each other's settings.
    /// </remarks>
    public int DatacenterBits { get; set; } = SnowflakeLayout.DefaultDatacenterBits;

    /// <summary>
    /// The number of bits for the timestamp offset, or <see langword="null"/> (the default) to use the remaining bits.
    /// All four fields together may use at most 63 bits.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The timestamp lasts 2^<see cref="TimestampBits"/> milliseconds after
    /// <see cref="Epoch"/> (41 bits: about 69 years). After that, <c>NextId()</c> throws a
    /// <see cref="Exceptions.SnowflakeClockException"/> instead of producing IDs that are too large or out of order.
    /// For example, 41 timestamp + 5 datacenter + 5 worker + 2 sequence bits keeps every ID below 2^53, so
    /// JavaScript can represent it exactly.
    /// </para>
    /// <para>
    /// When <see langword="null"/> and the other sizes are the defaults (12/5/5), IDs behave exactly as in Snowspeck 1.1
    /// and earlier: the timestamp has no limit (signed IDs turn negative after about 69 years, unsigned IDs wrap after
    /// about 139). When <see langword="null"/> with any other sizes, the timestamp gets the bits left of 63, and the
    /// limit above applies.
    /// </para>
    /// </remarks>
    public int? TimestampBits { get; set; }

    /// <summary>
    /// Max tolerated backward clock skew in milliseconds.
    /// If the clock drifts back by at most this amount, we will wait until the clock catches up.
    /// If it exceeds this amount, we throw.
    /// Default: 10 ms.
    /// </summary>
    public int MaxClockSkewMs { get; set; } = 10;
}
