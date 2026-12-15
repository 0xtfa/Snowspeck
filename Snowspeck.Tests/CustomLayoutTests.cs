using FluentAssertions;
using Snowspeck.Exceptions;
using Snowspeck.Metadata;
using Snowspeck.Services;

namespace Snowspeck.Tests;

public class CustomLayoutTests
{
    private const long DefaultEpoch = 1735689600000L; // 2025-01-01T00:00:00Z
    private const long T = 1793795696789L; // 2026-11-04T12:34:56.789Z
    private const long MaxJavaScriptSafeInteger = (1L << 53) - 1;

    // 41 timestamp + 5 datacenter + 5 worker + 2 sequence = 53 bits, the layout requested in issue #1.
    private static SnowflakeOptions JavaScriptSafe(short datacenterId = 3, short workerId = 7) => new()
    {
        DatacenterId = datacenterId,
        WorkerId = workerId,
        SequenceBits = 2,
        TimestampBits = 41,
    };

    [Fact]
    public void JavaScriptSafeLayout_ShouldProduceKnownValues()
    {
        // Expected values computed independently: ((T - epoch) << 12) | (3 << 7) | (7 << 2) | sequence.
        SignedSnowflakeService signed = new(JavaScriptSafe(), ScriptedTimeProvider.Sequence(T));
        UnsignedSnowflakeService unsigned = new(JavaScriptSafe(), ScriptedTimeProvider.Sequence(T));

        signed.NextId().Should().Be(238002572448156L);
        signed.NextId().Should().Be(238002572448157L);
        unsigned.NextId().Should().Be(238002572448156UL);
        unsigned.NextId().Should().Be(238002572448157UL);
    }

    [Fact]
    public void JavaScriptSafeLayout_ShouldStayBelow2To53_AndRoundTrip_UpToTheLastMillisecond()
    {
        long lastMillisecond = DefaultEpoch + (1L << 41) - 1;
        SignedSnowflakeService signed = new(JavaScriptSafe(31, 31), ScriptedTimeProvider.Sequence(lastMillisecond));
        UnsignedSnowflakeService unsigned = new(JavaScriptSafe(31, 31), ScriptedTimeProvider.Sequence(lastMillisecond));

        long[] signedIds = Enumerable.Range(0, 4).Select(_ => signed.NextId()).ToArray();
        ulong[] unsignedIds = Enumerable.Range(0, 4).Select(_ => unsigned.NextId()).ToArray();

        signedIds.Should().BeInAscendingOrder().And.OnlyContain(id => id > 0 && id <= MaxJavaScriptSafeInteger);
        signedIds[^1].Should().Be(MaxJavaScriptSafeInteger);
        unsignedIds.Select(id => (long)id).Should().Equal(signedIds);

        for (int sequence = 0; sequence < 4; sequence++)
        {
            SnowflakeMetadata expected = new(lastMillisecond, 31, 31, sequence);
            signed.Decode(signedIds[sequence]).Should().Be(expected);
            unsigned.Decode(unsignedIds[sequence]).Should().Be(expected);
        }
    }

    [Fact]
    public void NextId_ShouldThrow_OnceTheTimestampOutgrowsTimestampBits()
    {
        long lastMillisecond = DefaultEpoch + (1L << 41) - 1;
        ScriptedTimeProvider clock = ScriptedTimeProvider.Sequence(lastMillisecond, lastMillisecond + 1);
        SignedSnowflakeService service = new(JavaScriptSafe(), clock);

        service.NextId();
        Action act = () => service.NextId();

        act.Should().ThrowExactly<SnowflakeClockException>().WithMessage("*past the end of the 41-bit timestamp*");
    }

    [Fact]
    public void NextId_WithTimestampBitsOnTheDefaultSizes_ShouldThrowInsteadOfTurningNegative()
    {
        SnowflakeOptions options = new() { TimestampBits = 41, Epoch = T - (1L << 41) };
        SignedSnowflakeService service = new(options, ScriptedTimeProvider.Sequence(T));

        Action act = () => service.NextId();

        act.Should().ThrowExactly<SnowflakeClockException>();
    }

    [Fact]
    public void CustomLayoutWithoutTimestampBits_ShouldLimitTheTimestampToTheBitsLeftOf63()
    {
        // 2 + 5 + 5 leaves 51 timestamp bits. An epoch 2^51 ms back puts the clock just past them.
        SnowflakeOptions options = new() { SequenceBits = 2, Epoch = T - (1L << 51) };

        Action signed = () => new SignedSnowflakeService(options, ScriptedTimeProvider.Sequence(T)).NextId();
        Action unsigned = () => new UnsignedSnowflakeService(options, ScriptedTimeProvider.Sequence(T)).NextId();

        signed.Should().ThrowExactly<SnowflakeClockException>().WithMessage("*51-bit timestamp*");
        unsigned.Should().ThrowExactly<SnowflakeClockException>().WithMessage("*51-bit timestamp*");

        options.Epoch = T - (1L << 51) + 1;
        long id = new SignedSnowflakeService(options, ScriptedTimeProvider.Sequence(T)).NextId();
        id.Should().Be(((1L << 51) - 1) << 12);
    }

    [Fact]
    public void DefaultLayout_ShouldKeepTheUnsignedTimestampPast41Bits()
    {
        // Unsigned IDs have always had 42 usable timestamp bits (about 139 years). That must not change.
        SnowflakeOptions options = new() { DatacenterId = 3, WorkerId = 7, Epoch = T - (1L << 41) - 5 };
        UnsignedSnowflakeService service = new(options, ScriptedTimeProvider.Sequence(T));

        ulong id = service.NextId();

        id.Should().Be(9223372036876169216UL);
        service.Decode(id).Should().Be(new SnowflakeMetadata(T, 3, 7, 0));
    }

    [Fact]
    public void NextId_WithSmallSequence_ShouldWaitForTheNextMillisecondAfterFourIds()
    {
        // Calls 1-5 are NextId reading the clock; call 6 is the wait loop seeing the next millisecond.
        ScriptedTimeProvider clock = new(call => call <= 5 ? T : T + 1);
        SignedSnowflakeService service = new(JavaScriptSafe(), clock);

        long[] ids = Enumerable.Range(0, 5).Select(_ => service.NextId()).ToArray();

        ids.Should().BeInAscendingOrder().And.OnlyHaveUniqueItems();
        ids.Take(4).Select(id => service.Decode(id)).Should().Equal(
            Enumerable.Range(0, 4).Select(sequence => new SnowflakeMetadata(T, 3, 7, sequence)));
        service.Decode(ids[4]).Should().Be(new SnowflakeMetadata(T + 1, 3, 7, 0));
        clock.Calls.Should().Be(6);
    }

    [Fact]
    public void NextId_WithZeroBitFields_ShouldIssueOneIdPerMillisecond()
    {
        SnowflakeOptions options = new() { SequenceBits = 0, WorkerBits = 0, DatacenterBits = 0 };
        UnsignedSnowflakeService service = new(options, ScriptedTimeProvider.Sequence(T, T, T + 1));

        ulong first = service.NextId();
        ulong second = service.NextId();

        first.Should().Be((ulong)(T - DefaultEpoch));
        second.Should().Be(first + 1);
        service.Decode(second).Should().Be(new SnowflakeMetadata(T + 1, 0, 0, 0));
    }

    [Fact]
    public void NextId_UnderContention_WithCustomLayout_ShouldStayUniqueAndIncreasingPerThread()
    {
        SnowflakeOptions options = new() { SequenceBits = 4, WorkerBits = 10, DatacenterBits = 3, WorkerId = 1023, DatacenterId = 7 };
        SignedSnowflakeService service = new(options);
        long[][] perThread = new long[4][];

        Parallel.For(0, perThread.Length, new ParallelOptions { MaxDegreeOfParallelism = perThread.Length }, thread =>
        {
            long[] ids = new long[2_000]; // 16 IDs per millisecond, so threads keep waiting for the next one.
            for (int i = 0; i < ids.Length; i++)
                ids[i] = service.NextId();
            perThread[thread] = ids;
        });

        foreach (long[] ids in perThread)
            ids.Should().BeInAscendingOrder();

        long[] all = perThread.SelectMany(ids => ids).ToArray();
        all.Should().OnlyHaveUniqueItems();
        all.Select(id => service.Decode(id)).Should().OnlyContain(m => m.WorkerId == 1023 && m.DatacenterId == 7 && m.Sequence < 16);
    }

    [Fact]
    public void Layout_ShouldDescribeTheConfiguredSizes()
    {
        LayoutProbe defaults = new(new SnowflakeOptions());
        LayoutProbe custom = new(JavaScriptSafe());

        defaults.Exposed.Should().BeEquivalentTo(new
        {
            SequenceBits = 12, WorkerBits = 5, DatacenterBits = 5, TimestampBits = (int?)null,
            WorkerShift = 12, DatacenterShift = 17, TimestampShift = 22,
            SequenceMask = 4095L, WorkerMask = 31L, DatacenterMask = 31L, MaxTimestampOffset = (long?)null,
            HasDefaultPositions = true,
        });
        custom.Exposed.Should().BeEquivalentTo(new
        {
            SequenceBits = 2, WorkerBits = 5, DatacenterBits = 5, TimestampBits = (int?)41,
            WorkerShift = 2, DatacenterShift = 7, TimestampShift = 12,
            SequenceMask = 3L, WorkerMask = 31L, DatacenterMask = 31L, MaxTimestampOffset = (long?)((1L << 41) - 1),
            HasDefaultPositions = false,
        });
    }

    private sealed class LayoutProbe(SnowflakeOptions options) : SnowflakeServiceBase<long>(options)
    {
        public SnowflakeLayout Exposed => Layout;

        protected override bool SupportsCustomLayouts => true;

        protected override long ComposeId(long timestampOffset, short datacenterId, short workerId, long sequence) => 0;

        protected override SnowflakeMetadata ParseId(long id, long epoch) => default;
    }
}
