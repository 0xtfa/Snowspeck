using FluentAssertions;
using Microsoft.Extensions.Options;
using Snowspeck.Services;

namespace Snowspeck.Tests;

public class OptionsValidationTests
{
    [Theory]
    [InlineData((short)-1)]
    [InlineData((short)32)]
    public void Constructor_ShouldThrow_WhenDatacenterIdOutOfRange(short datacenterId)
    {
        Action act = () => _ = new SignedSnowflakeService(new SnowflakeOptions { DatacenterId = datacenterId });

        act.Should().ThrowExactly<ArgumentOutOfRangeException>().Which.ParamName.Should().Be("DatacenterId");
    }

    [Fact]
    public void Constructor_ShouldThrow_WhenMaxClockSkewIsNegative()
    {
        Action act = () => _ = new UnsignedSnowflakeService(new SnowflakeOptions { MaxClockSkewMs = -1 });

        act.Should().ThrowExactly<ArgumentOutOfRangeException>().Which.ParamName.Should().Be("MaxClockSkewMs");
    }

    [Fact]
    public void Constructor_ShouldAcceptLargestIds()
    {
        SnowflakeOptions options = new() { DatacenterId = 31, WorkerId = 31 };
        SignedSnowflakeService service = new(options);

        (long _, short datacenterId, short workerId, long _) = service.Decode(service.NextId());

        datacenterId.Should().Be(31);
        workerId.Should().Be(31);
    }

    [Theory]
    [InlineData(-1, 5, 5, null, "SequenceBits")]
    [InlineData(63, 5, 5, null, "SequenceBits")]
    [InlineData(12, -1, 5, null, "WorkerBits")]
    [InlineData(12, 16, 5, null, "WorkerBits")]
    [InlineData(12, 5, -1, null, "DatacenterBits")]
    [InlineData(12, 5, 16, null, "DatacenterBits")]
    [InlineData(12, 5, 5, 0, "TimestampBits")]
    [InlineData(12, 5, 5, 64, "TimestampBits")]
    [InlineData(12, 5, 5, 42, "TimestampBits")]      // 64 bits in total
    [InlineData(2, 5, 5, 52, "TimestampBits")]       // 64 bits in total
    [InlineData(33, 15, 15, null, "SequenceBits")]   // leaves no bits for the timestamp
    public void Constructor_ShouldThrow_ForInvalidLayouts(
        int sequenceBits, int workerBits, int datacenterBits, int? timestampBits, string paramName)
    {
        SnowflakeOptions options = new()
        {
            SequenceBits = sequenceBits,
            WorkerBits = workerBits,
            DatacenterBits = datacenterBits,
            TimestampBits = timestampBits,
        };

        Action signed = () => _ = new SignedSnowflakeService(options);
        Action unsigned = () => _ = new UnsignedSnowflakeService(options);

        signed.Should().ThrowExactly<ArgumentOutOfRangeException>().Which.ParamName.Should().Be(paramName);
        unsigned.Should().ThrowExactly<ArgumentOutOfRangeException>().Which.ParamName.Should().Be(paramName);
    }

    [Theory]
    [InlineData(12, 5, 5, 41)]    // the default sizes, with an explicit limit: 63 bits
    [InlineData(2, 5, 5, 41)]     // JavaScript-safe: 53 bits
    [InlineData(0, 0, 0, 63)]
    [InlineData(62, 0, 0, null)]  // the timestamp gets the 1 bit left
    [InlineData(22, 15, 15, 11)]
    public void Constructor_ShouldAcceptValidLayouts(int sequenceBits, int workerBits, int datacenterBits, int? timestampBits)
    {
        SnowflakeOptions options = new()
        {
            SequenceBits = sequenceBits,
            WorkerBits = workerBits,
            DatacenterBits = datacenterBits,
            TimestampBits = timestampBits,
        };

        Action act = () =>
        {
            _ = new SignedSnowflakeService(options);
            _ = new UnsignedSnowflakeService(options);
        };

        act.Should().NotThrow();
    }

    [Theory]
    [InlineData(0, 0, (short)0, (short)0)]
    [InlineData(3, 10, (short)7, (short)1023)]
    [InlineData(15, 15, (short)32767, (short)32767)]
    public void Constructor_ShouldAcceptIdsUpToTheConfiguredSizes(int datacenterBits, int workerBits, short datacenterId, short workerId)
    {
        SnowflakeOptions options = new()
        {
            DatacenterBits = datacenterBits, WorkerBits = workerBits, SequenceBits = 2,
            DatacenterId = datacenterId, WorkerId = workerId,
        };
        // 15 + 15 + 2 bits leave a 31-bit timestamp (about 25 days), so the clock must be close to the epoch.
        SignedSnowflakeService service = new(options, ScriptedTimeProvider.Sequence(options.Epoch + 1000));

        (long _, short decodedDatacenterId, short decodedWorkerId, long _) = service.Decode(service.NextId());

        decodedDatacenterId.Should().Be(datacenterId);
        decodedWorkerId.Should().Be(workerId);
    }

    [Theory]
    [InlineData(0, 5, (short)1, (short)0, "DatacenterId", "DatacenterId must be between 0 and 0.")]
    [InlineData(5, 0, (short)0, (short)1, "WorkerId", "WorkerId must be between 0 and 0.")]
    [InlineData(3, 10, (short)8, (short)0, "DatacenterId", "DatacenterId must be between 0 and 7.")]
    [InlineData(3, 10, (short)0, (short)1024, "WorkerId", "WorkerId must be between 0 and 1023.")]
    public void Constructor_ShouldThrow_WhenIdsExceedTheConfiguredSizes(
        int datacenterBits, int workerBits, short datacenterId, short workerId, string paramName, string message)
    {
        SnowflakeOptions options = new()
        {
            DatacenterBits = datacenterBits, WorkerBits = workerBits, DatacenterId = datacenterId, WorkerId = workerId,
        };

        Action act = () => _ = new UnsignedSnowflakeService(options);

        act.Should().ThrowExactly<ArgumentOutOfRangeException>()
            .WithMessage(message + "*")
            .Which.ParamName.Should().Be(paramName);
    }

    [Fact]
    public void Constructors_ShouldThrowArgumentNull_ForNullArguments()
    {
        SnowflakeOptions options = new();

        FluentActions.Invoking(() => new SignedSnowflakeService((SnowflakeOptions)null!)).Should().Throw<ArgumentNullException>();
        FluentActions.Invoking(() => new SignedSnowflakeService((IOptions<SnowflakeOptions>)null!)).Should().Throw<ArgumentNullException>();
        FluentActions.Invoking(() => new SignedSnowflakeService(options, null!)).Should().Throw<ArgumentNullException>();
        FluentActions.Invoking(() => new UnsignedSnowflakeService((SnowflakeOptions)null!)).Should().Throw<ArgumentNullException>();
        FluentActions.Invoking(() => new UnsignedSnowflakeService((IOptions<SnowflakeOptions>)null!)).Should().Throw<ArgumentNullException>();
        FluentActions.Invoking(() => new UnsignedSnowflakeService(options, null!)).Should().Throw<ArgumentNullException>();
    }
}
