using FluentAssertions;
using Snowspeck.Metadata;
using Snowspeck.Services;

namespace Snowspeck.Tests;

/// <summary>
/// Derived classes written for Snowspeck 1.1 and earlier compose and parse IDs with the protected constants.
/// These tests fail to compile if a constant stops being a <c>const</c> (package validation does not catch that).
/// </summary>
public class ConstantSubclassTests
{
    private const long T = 1793795696789L; // 2026-11-04T12:34:56.789Z

    [Fact]
    public void ProtectedConstants_ShouldStayCompileTimeConstantsWithTheDefaultValues()
    {
        LegacyUnsignedGenerator.Constants.Should().Equal(12, 5, 5, 4095, 12, 17, 22);
    }

    [Fact]
    public void LegacySubclass_ShouldMatchTheBuiltInGenerator_WithTheDefaultLayout()
    {
        SnowflakeOptions options = new() { DatacenterId = 3, WorkerId = 7 };
        LegacyUnsignedGenerator legacy = new(options, ScriptedTimeProvider.Sequence(T));
        UnsignedSnowflakeService builtIn = new(options, ScriptedTimeProvider.Sequence(T));

        ulong id = legacy.NextId();

        id.Should().Be(builtIn.NextId()).And.Be(243714634186911744UL);
        legacy.Decode(id).Should().Be(new SnowflakeMetadata(T, 3, 7, 0));
    }

    [Fact]
    public void LegacySubclass_ShouldAcceptTimestampBits_BecauseItDoesNotMoveAnyField()
    {
        LegacyUnsignedGenerator legacy = new(new SnowflakeOptions { TimestampBits = 41 }, ScriptedTimeProvider.Sequence(T));

        legacy.Decode(legacy.NextId()).Timestamp.Should().Be(T);
    }

    [Theory]
    [InlineData(2, 5, 5)]
    [InlineData(12, 4, 5)]
    [InlineData(12, 5, 6)]
    public void LegacySubclass_ShouldBeRejected_WhenTheLayoutMovesAField(int sequenceBits, int workerBits, int datacenterBits)
    {
        SnowflakeOptions options = new() { SequenceBits = sequenceBits, WorkerBits = workerBits, DatacenterBits = datacenterBits };

        Action act = () => _ = new LegacyUnsignedGenerator(options, TimeProvider.System);

        act.Should().ThrowExactly<ArgumentException>()
            .WithMessage("LegacyUnsignedGenerator only supports the default*SupportsCustomLayouts*")
            .Which.ParamName.Should().Be("options");
    }

    private sealed class LegacyUnsignedGenerator(SnowflakeOptions options, TimeProvider timeProvider)
        : SnowflakeServiceBase<ulong>(options, timeProvider)
    {
        // Using the members in const declarations only compiles while they are constants.
        private const int Sequence = SequenceBits;
        private const int Worker = WorkerBits;
        private const int Datacenter = DatacenterBits;
        private const long Mask = SequenceMask;
        private const int Shifts = WorkerShift + DcShift * 100 + TsShift * 10_000;

        public static long[] Constants => [Sequence, Worker, Datacenter, Mask, Shifts % 100, Shifts / 100 % 100, Shifts / 10_000];

        protected override ulong ComposeId(long timestampOffset, short datacenterId, short workerId, long sequence) =>
            ((ulong)timestampOffset << TsShift) | ((ulong)datacenterId << DcShift) | ((ulong)workerId << WorkerShift) | (ulong)sequence;

        // ulong & SequenceMask only compiles while SequenceMask is a constant: a long field would fail with CS0019.
        protected override SnowflakeMetadata ParseId(ulong id, long epoch) => new(
            (long)(id >> TsShift) + epoch,
            (short)((id >> DcShift) & ((1UL << DatacenterBits) - 1)),
            (short)((id >> WorkerShift) & ((1UL << WorkerBits) - 1)),
            (long)(id & SequenceMask));
    }
}
