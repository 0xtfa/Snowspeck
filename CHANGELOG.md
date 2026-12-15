# Changelog

All notable changes to Snowspeck are documented here. This project follows [Semantic Versioning](https://semver.org/).

## Unreleased

A drop-in update: the public API only gains additions, and it is checked against 1.1.0 on every build. With the default
options, IDs keep exactly the same bit layout and behavior.

### Added

- **Configurable bit layout** ([#1](https://github.com/0xtfa/Snowspeck/issues/1)). `SnowflakeOptions` gains
  `SequenceBits`, `WorkerBits` and `DatacenterBits` (defaults 12, 5 and 5) and an optional `TimestampBits`. For example,
  41 + 5 + 5 + 2 bits keeps every ID below 2⁵³, so JavaScript can represent it exactly.
  - Layouts are validated when the generator is created: worker and datacenter fields can use 0–15 bits, the sequence
    0–62, and all fields together at most 63 bits, for signed and unsigned IDs alike. `WorkerId` and `DatacenterId` are
    checked against the configured sizes. Errors are `ArgumentOutOfRangeException`s whose `ParamName` names the option.
  - A layout with a timestamp limit (any layout other than the default, or one that sets `TimestampBits`) makes
    `NextId()` throw a `SnowflakeClockException` once the timestamp no longer fits, instead of producing IDs that are
    too large. The default layout keeps its previous behavior and has no such limit.
  - Never change the layout once IDs have been issued: IDs from different layouts can collide, and `Decode` only reads
    IDs correctly with the layout they were generated with.
- `SnowflakeLayout`, which describes the resolved layout, and the protected `SnowflakeServiceBase<TId>.Layout` property
  and `SupportsCustomLayouts` property for derived generators.
- Targets .NET 11 in addition to .NET 8 and .NET 10.
- README sections on choosing a layout (with lifetimes and example layouts), strings versus 53-bit layouts for
  JavaScript, every validation error and exception, configuration files, upgrading and compatibility.

### Changed

- The protected constants of `SnowflakeServiceBase<TId>` (`SequenceBits`, `TsShift` and so on) are unchanged and still
  constants, but now describe only the default layout. A derived class that uses them keeps working with the default
  sizes and with `TimestampBits`. Options that move a field throw an `ArgumentException` for such a class, rather than
  letting it produce wrong IDs, until it reads `Layout` instead and overrides `SupportsCustomLayouts` to return `true`.
- Documented that `AddSnowspeck` and `AddSnowspeckUnsigned` configure the same `SnowflakeOptions`, so calling both on one
  container gives both generators the same `DatacenterId`/`WorkerId` pair. This is unchanged from earlier versions.
- The minimum `Microsoft.Extensions.Options` dependency is still 8.0.0. .NET 8 is out of support since November 2026,
  but Snowspeck still targets it, so upgrading never forces a framework upgrade.

## 1.1.0

A drop-in update: the public API only gains additions, and it is checked against 1.0.2 on every build. IDs keep exactly
the same bit layout, so IDs created by 1.0.x decode identically, and IDs keep increasing across the upgrade. One narrow
behavior change is listed under **Changed**.

### Fixed

- **Up to ~14× higher throughput on Windows under load.** When more than 4096 IDs were requested within one millisecond,
  the generator waited for the next millisecond with `Thread.Sleep(1)`, which on Windows typically blocks for about
  15 ms. Measured on Windows: ~300 IDs/ms before; after, ~4,090 IDs/ms with up to 8 threads and ~4,010 IDs/ms with 32
  (the design limit is 4096). Linux and macOS were affected much less, because `Thread.Sleep(1)` there is close to 1 ms.
- `NextId()` could throw a false `SnowflakeClockException` ("System clock moved backwards") on a healthy clock. It happened
  when a thread was paused between reading the clock and reading the generator state while other threads kept issuing
  IDs, for example with more busy threads than CPU cores. Callers saw the exception, but no duplicate IDs were produced.
- `NextId()` could block for as long as the clock stayed behind if the clock jumped backwards while the generator was
  already waiting for the next millisecond. It now throws `SnowflakeClockException` when that jump exceeds
  `MaxClockSkewMs`, as the option is documented to do.
- When the current time is earlier than `SnowflakeOptions.Epoch` (for example, an epoch in microseconds or ticks instead of
  milliseconds), the `SnowflakeClockException` message now says so instead of reporting a backward clock jump.
- The `IOptions<SnowflakeOptions>` constructors throw `ArgumentNullException` instead of `NullReferenceException`
  when passed `null`.

### Added

- Targets .NET 10 in addition to .NET 8.
- `SignedSnowflakeService(SnowflakeOptions, TimeProvider)` and `UnsignedSnowflakeService(SnowflakeOptions, TimeProvider)`
  constructors (and a matching protected constructor on `SnowflakeServiceBase<TId>`) to control the clock in tests.
  `AddSnowspeck` and `AddSnowspeckUnsigned` are unchanged and keep using the system clock.
- IntelliSense documentation is now included in the package.
- Source Link and a symbol package (`.snupkg`), so you can step into Snowspeck while debugging.
- The library is marked as trimming and Native AOT compatible.

### Changed

- If you register a `SnowflakeOptions` instance and a `TimeProvider` in the container yourself and map the interface to a
  generator type (`AddSingleton<ISnowflakeGenerator<long>, SignedSnowflakeService>()`), the container now picks the new
  constructor, so the generator uses that `TimeProvider` instead of the system clock. `AddSnowspeck` and
  `AddSnowspeckUnsigned` are not affected.
- Documentation fixes: README samples now compile (`ISnowflakeGenerator<long>` instead of the non-existent
  `ISnowflakeGenerator`) and cover clock handling, JavaScript/JSON precision, testing and extensibility.
- The minimum `Microsoft.Extensions.Options` dependency is still 8.0.0, so upgrading Snowspeck never forces other
  package upgrades.

## 1.0.2

- `SnowflakeOptions` properties have public setters (instead of `init`), so the options can be configured through
  `AddSnowspeck(options => ...)`.

## 1.0.1 and 1.0.0

- Initial releases.
