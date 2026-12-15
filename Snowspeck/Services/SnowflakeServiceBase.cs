// Copyright (c) 2025 Tiago Ferreira Alves. Licensed under the MIT License.
using System.Runtime.CompilerServices;
using Snowspeck.Exceptions;
using Snowspeck.Interfaces;
using Snowspeck.Metadata;

namespace Snowspeck.Services;

/// <summary>
/// Base class for Snowflake ID generators. It implements the lock-free, thread-safe generation
/// algorithm and leaves encoding the components into <typeparamref name="TId"/> to derived classes.
/// </summary>
/// <typeparam name="TId">The numeric type of the generated IDs.</typeparam>
/// <remarks>
/// <para>
/// IDs use the layout <c>[timestamp offset][datacenter][worker][sequence]</c>, by default
/// <c>[41-bit timestamp offset][5-bit datacenter][5-bit worker][12-bit sequence]</c>. The sizes are configurable
/// through <see cref="SnowflakeOptions"/>, and <see cref="Layout"/> describes the configured layout.
/// A single instance generates at most 2^<see cref="SnowflakeLayout.SequenceBits"/> IDs per millisecond (4096 by
/// default), and every instance that runs at the same time must use a different
/// <see cref="SnowflakeOptions.DatacenterId"/>/<see cref="SnowflakeOptions.WorkerId"/> pair.
/// </para>
/// <para>
/// The protected constants (<see cref="SequenceBits"/>, <see cref="TsShift"/> and so on) describe only the default
/// layout. A derived class that composes or parses IDs with them must not be used with other sizes, so this class
/// rejects such options unless the derived class overrides <see cref="SupportsCustomLayouts"/> to return
/// <see langword="true"/>, which it should do once it reads <see cref="Layout"/> instead.
/// </para>
/// </remarks>
public abstract class SnowflakeServiceBase<TId> : ISnowflakeGenerator<TId>
{
    // Protected accessors for extensibility

    /// <summary>Gets the configured epoch, in Unix time milliseconds.</summary>
    protected long Epoch => _epoch;

    /// <summary>Gets the maximum tolerated backward clock movement, in milliseconds.</summary>
    protected int MaxClockSkewMs => _maxClockSkewMs;

    /// <summary>Gets the configured datacenter identifier.</summary>
    protected short DatacenterId => _datacenterId;

    /// <summary>Gets the configured worker identifier.</summary>
    protected short WorkerId => _workerId;

    /// <summary>Gets the configured bit layout of the IDs.</summary>
    protected SnowflakeLayout Layout => _layout;

    /// <summary>
    /// Gets whether this generator composes and parses IDs with <see cref="Layout"/>, so it supports sizes other than
    /// the defaults. Returns <see langword="false"/> unless overridden, because a derived class written for
    /// Snowspeck 1.1 or earlier necessarily uses the constants of the default layout.
    /// </summary>
    /// <remarks>
    /// This is read by the constructor, before the derived class's constructor runs, so an override must return a
    /// constant.
    /// </remarks>
    protected virtual bool SupportsCustomLayouts => false;

    private long _state;

    private readonly long  _epoch;
    private readonly short _datacenterId;
    private readonly short _workerId;
    private readonly int _maxClockSkewMs;
    private readonly TimeProvider _timeProvider;
    private readonly SnowflakeLayout _layout;

    // Copied out of _layout, because NextId reads them on every call.
    private readonly int _sequenceBits;
    private readonly long _sequenceMask;
    private readonly long _maxTimestampOffset;

    // The default layout: [41-bit timestamp offset][5-bit DC][5-bit worker][12-bit seq].
    // These stay for derived classes written for 1.x; the generator itself reads _layout.

    /// <summary>The number of bits used for the per-millisecond sequence in the default layout. See <see cref="Layout"/>.</summary>
    protected const int SequenceBits = 12;

    /// <summary>The number of bits used for the worker identifier in the default layout. See <see cref="Layout"/>.</summary>
    protected const int WorkerBits = 5;

    /// <summary>The number of bits used for the datacenter identifier in the default layout. See <see cref="Layout"/>.</summary>
    protected const int DatacenterBits = 5;

    /// <summary>The mask that extracts the sequence from an ID in the default layout. See <see cref="Layout"/>.</summary>
    protected const long SequenceMask = (1L << SequenceBits) - 1;

    /// <summary>The bit position of the worker identifier in the default layout. See <see cref="Layout"/>.</summary>
    protected const int WorkerShift = SequenceBits;

    /// <summary>The bit position of the datacenter identifier in the default layout. See <see cref="Layout"/>.</summary>
    protected const int DcShift = SequenceBits + WorkerBits;

    /// <summary>The bit position of the timestamp offset in the default layout. See <see cref="Layout"/>.</summary>
    protected const int TsShift = SequenceBits + WorkerBits + DatacenterBits;

    /// <summary>
    /// Initializes the generator with the given options, reading time from the system clock.
    /// </summary>
    /// <param name="options">The generator options.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">An option is outside its valid range.</exception>
    protected SnowflakeServiceBase(SnowflakeOptions options) : this(options, TimeProvider.System) { }

    /// <summary>
    /// Initializes the generator with the given options, reading time from <paramref name="timeProvider"/>.
    /// </summary>
    /// <param name="options">The generator options.</param>
    /// <param name="timeProvider">The source of the current time, typically <see cref="TimeProvider.System"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> or <paramref name="timeProvider"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">An option is outside its valid range.</exception>
    /// <exception cref="ArgumentException">
    /// The options describe a custom layout, but this generator does not override <see cref="SupportsCustomLayouts"/>.
    /// </exception>
    protected SnowflakeServiceBase(SnowflakeOptions options, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _epoch = options.Epoch;
        _datacenterId = options.DatacenterId;
        _workerId = options.WorkerId;
        _maxClockSkewMs = options.MaxClockSkewMs;
        _timeProvider = timeProvider;
        _layout = SnowflakeLayout.From(options);
        _sequenceBits = _layout.SequenceBits;
        _sequenceMask = _layout.SequenceMask;
        _maxTimestampOffset = _layout.MaxTimestampOffset ?? long.MaxValue;

        if (!_layout.HasDefaultPositions && !SupportsCustomLayouts)
            throw new ArgumentException(
                $"{GetType().Name} only supports the default 12-bit sequence, 5-bit worker and 5-bit datacenter " +
                $"sizes. It must override {nameof(SupportsCustomLayouts)} and read {nameof(Layout)} to support " +
                "other sizes.", nameof(options));

        long maxDcId = _layout.DatacenterMask;
        if (_datacenterId < 0 || _datacenterId > maxDcId)
            throw new ArgumentOutOfRangeException(
                nameof(options.DatacenterId), $"DatacenterId must be between 0 and {maxDcId}.");

        long maxWorkerId = _layout.WorkerMask;
        if (_workerId < 0 || _workerId > maxWorkerId)
            throw new ArgumentOutOfRangeException(
                nameof(options.WorkerId), $"WorkerId must be between 0 and {maxWorkerId}.");

        if (_maxClockSkewMs < 0)
            throw new ArgumentOutOfRangeException(
                nameof(options.MaxClockSkewMs), "MaxClockSkewMs must be >= 0.");
    }

    /// <inheritdoc />
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public TId NextId()
    {
        while (true)
        {
            // Read the state before the clock. In the other order, a thread paused between the two reads can see
            // a state newer than its stale clock value and misreport that as the clock moving backwards.
            long oldState = Volatile.Read(ref _state);

            long nowMs = GetCurrentTimestamp();
            long nowOffset = nowMs - _epoch;

            long lastOff = oldState >> _sequenceBits;
            long seq = oldState & _sequenceMask;

            if (nowOffset < lastOff)
            {
                nowOffset = HandleClockSkew(nowOffset, lastOff);
            }

            long newOff, newSeq;
            if (nowOffset == lastOff)
            {
                newOff = lastOff;
                newSeq = (seq + 1) & _sequenceMask;

                if (newSeq == 0)
                {
                    newOff = WaitForNextMillisOffset(lastOff);
                    newSeq = 0;
                }
            }
            else
            {
                newOff = nowOffset;
                newSeq = 0;
            }

            if (newOff > _maxTimestampOffset)
                throw CreateLayoutExhaustedException(newOff);

            long newState = (newOff << _sequenceBits) | newSeq;

            if (Interlocked.CompareExchange(ref _state, newState, oldState) == oldState)
                return ComposeId(newOff, _datacenterId, _workerId, newSeq);
        }
    }

    /// <inheritdoc />
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public SnowflakeMetadata Decode(TId id) => ParseId(id, _epoch);

    /// <summary>
    /// Combines the components into an ID.
    /// </summary>
    /// <param name="timestampOffset">Milliseconds elapsed since <see cref="Epoch"/>.</param>
    /// <param name="datacenterId">The datacenter identifier.</param>
    /// <param name="workerId">The worker identifier.</param>
    /// <param name="sequence">The per-millisecond sequence number.</param>
    /// <returns>The composed ID.</returns>
    protected abstract TId ComposeId(long timestampOffset, short datacenterId, short workerId, long sequence);

    /// <summary>
    /// Splits an ID into its components.
    /// </summary>
    /// <param name="id">The ID to decode.</param>
    /// <param name="epoch">The epoch, in Unix time milliseconds, to add back to the timestamp offset.</param>
    /// <returns>The decoded components, with an absolute Unix timestamp in milliseconds.</returns>
    protected abstract SnowflakeMetadata ParseId(TId id, long epoch);

    /// <summary>
    /// Gets the current time as Unix time milliseconds.
    /// </summary>
    /// <returns>The current Unix time, in milliseconds.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    protected virtual long GetCurrentTimestamp() => _timeProvider.GetUtcNow().ToUnixTimeMilliseconds();

    /// <summary>
    /// Waits until the clock moves past <paramref name="lastOffset"/>.
    /// </summary>
    /// <param name="lastOffset">The timestamp offset of the most recently generated ID.</param>
    /// <returns>The current timestamp offset, which is greater than <paramref name="lastOffset"/>.</returns>
    /// <exception cref="SnowflakeClockException">
    /// The clock moved backwards by more than <see cref="MaxClockSkewMs"/> while waiting.
    /// </exception>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    protected virtual long WaitForNextMillisOffset(long lastOffset)
    {
        SpinWait spinner = default;
        long latest = long.MinValue;

        while (true)
        {
            long off = GetCurrentTimestamp() - _epoch;
            if (off > lastOffset)
                return off;

            // If the clock jumps backwards while we wait, give up instead of blocking until it catches up again.
            if (off > latest)
                latest = off;
            else if (latest - off > _maxClockSkewMs)
                throw CreateClockException(off, latest - off);

            if (off == lastOffset)
            {
                // The next millisecond is less than 1 ms away. Never fall back to Thread.Sleep(1) here:
                // on Windows it typically blocks for ~15 ms, which caps throughput far below 4096 IDs/ms.
                spinner.SpinOnce(sleep1Threshold: -1);
            }
            else
            {
                // Waiting out a backwards clock adjustment, which can take several milliseconds.
                spinner.SpinOnce();
            }
        }
    }

    /// <summary>
    /// Called when the clock reads earlier than the timestamp of the most recently generated ID.
    /// </summary>
    /// <param name="nowOffset">The current timestamp offset.</param>
    /// <param name="lastOffset">The timestamp offset of the most recently generated ID.</param>
    /// <returns>A timestamp offset that is greater than or equal to <paramref name="lastOffset"/>.</returns>
    /// <exception cref="SnowflakeClockException">
    /// The clock moved backwards by more than <see cref="MaxClockSkewMs"/>.
    /// </exception>
    protected virtual long HandleClockSkew(long nowOffset, long lastOffset)
    {
        long drift = lastOffset - nowOffset;
        if (drift <= _maxClockSkewMs) return WaitForNextMillisOffset(lastOffset);
        throw CreateClockException(nowOffset, drift);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private SnowflakeClockException CreateClockException(long nowOffset, long drift)
    {
        if (nowOffset < 0)
        {
            return new SnowflakeClockException(
                $"The system clock reads {-nowOffset} ms earlier than the configured epoch ({_epoch}). " +
                "SnowflakeOptions.Epoch must be a Unix timestamp in milliseconds that is not in the future.");
        }

        return new SnowflakeClockException(
            $"System clock moved backwards by {drift} ms (max tolerated {_maxClockSkewMs} ms).");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private SnowflakeClockException CreateLayoutExhaustedException(long offset)
    {
        DateTimeOffset end = DateTimeOffset.FromUnixTimeMilliseconds(_epoch + _maxTimestampOffset);
        return new SnowflakeClockException(
            $"The clock reads {offset} ms after the epoch ({_epoch}), past the end of the {_layout.TimestampBits}-bit " +
            $"timestamp in the configured layout ({end:u}). No more IDs can be generated with this epoch and layout.");
    }
}
