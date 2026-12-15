# Snowspeck
**A lightweight, thread-safe, extensible, and decodable Snowflake ID generator for .NET.**

![NuGet](https://img.shields.io/nuget/v/Snowspeck.svg)
![License: MIT](https://img.shields.io/badge/license-MIT-yellow.svg)

---

## Features

- 64-bit unique, time-ordered ID generation
- Fully thread-safe and lock-free
- Up to 4096 IDs per millisecond per generator with the default layout
- Configurable bit layout, for example 53-bit IDs that are safe in JavaScript
- Decodable (timestamp, datacenter ID, worker ID, sequence)
- Testable: supply a `TimeProvider` to control the clock
- Trimming and Native AOT compatible
- Minimal dependencies (`Microsoft.Extensions.Options`)
- Great for distributed systems and high-throughput workloads

Supports **.NET 8**, **.NET 10** and **.NET 11** (and later).

---

## Contents

- [What is a Snowflake ID?](#what-is-a-snowflake-id)
- [Installation](#installation)
- [Implementations](#implementations)
- [Quick Start](#quick-start)
- [Configurable Bit Layout](#configurable-bit-layout)
- [Clock Handling](#clock-handling)
- [Using IDs in JavaScript / JSON](#using-ids-in-javascript--json)
- [Errors and Validation](#errors-and-validation)
- [Testing](#testing)
- [Extensibility](#extensibility)
- [Upgrading](#upgrading)
- [Compatibility](#compatibility)

---

## What is a Snowflake ID?

A Snowflake ID is a 64-bit integer **originally developed by Twitter** to generate unique, time-ordered identifiers in distributed systems.

It typically encodes:
- A timestamp (usually in milliseconds)
- A machine or worker ID (identifying the node that generated the ID)
- A sequence number (to prevent collisions when generating multiple IDs in the same millisecond)

This structure ensures:
- Globally unique identifiers without coordination between nodes
- IDs that increase over time (sortable)
- High-performance generation, suitable for distributed environments

### Disclaimer

Snowflake IDs are intentionally decodable and expose metadata like generation time and worker identity.  
They are **not cryptographically secure** and should **not** be used to encode sensitive or private information.

Use them only for **unique, ordered identifiers**, not for hiding or securing data.

---

## Installation

Using the CLI:

```bash
dotnet add package Snowspeck
```

Or via the NuGet Package Manager:

```powershell
Install-Package Snowspeck
```

---

## Implementations

Snowspeck offers **two implementations** of the generator, depending on whether you prefer signed or unsigned IDs:

| Class                       | Interface                   | Return Type | Lifetime from epoch | Notes                                       |
|----------------------------|-----------------------------|-------------|---------------------|---------------------------------------------|
| `SignedSnowflakeService`   | `ISnowflakeGenerator<long>`  | `long`      | ~69 years (positive) | Default in DI setup, fits in signed columns |
| `UnsignedSnowflakeService` | `ISnowflakeGenerator<ulong>` | `ulong`     | ~139 years          | Use when unsigned is OK                     |

The lifetimes are for the default layout. With a [custom layout](#configurable-bit-layout), both implementations
produce the same values and last as long as the timestamp field allows.

Both use the same structure by default (see [Configurable Bit Layout](#configurable-bit-layout) to change it):

| Bits | Field          | Range                         |
|------|----------------|-------------------------------|
| 41   | Timestamp      | Milliseconds since the epoch  |
| 5    | Datacenter ID  | 0–31                          |
| 5    | Worker ID      | 0–31                          |
| 12   | Sequence       | 0–4095 per millisecond        |

The fields are stored from the most to the least significant bit in this order: timestamp, datacenter ID, worker ID,
sequence. Unsigned IDs can also use the 64th bit for the timestamp, which is why they last twice as long.

Choose the implementation that best fits your database, serialization, or sorting needs.

> **Important:** every generator that runs at the same time must have a unique `DatacenterId`/`WorkerId` pair.
> Create **one** generator per process and reuse it (register it as a singleton). Two generators with the same
> pair, even inside the same process, can produce duplicate IDs.

IDs from one generator are unique and strictly increasing. IDs from different generators are unique as long as their
`DatacenterId`/`WorkerId` pairs differ, and are ordered by time (to the millisecond) but not strictly across generators.

---

## Quick Start

### Manual Instantiation

```csharp
using Snowspeck;
using Snowspeck.Interfaces;
using Snowspeck.Services;

var options = new SnowflakeOptions
{
    DatacenterId = 1, // 0–31
    WorkerId = 1,     // 0–31, unique per datacenter
    Epoch = 1735689600000L // (optional) Default is 1735689600000L -> Jan 1, 2025
};

ISnowflakeGenerator<long> generator = new SignedSnowflakeService(options);
long id = generator.NextId();
```

---

### Dependency Injection (ASP.NET Core)

```csharp
using Snowspeck.Extensions;

builder.Services.AddSnowspeck(options =>
{
    options.WorkerId = 1;
    options.Epoch = 1735689600000L; // (optional) Default is 1735689600000L -> Jan 1, 2025
});
```

```csharp
builder.Services.AddSnowspeckUnsigned(options =>
{
    options.WorkerId = 1;
    options.Epoch = 1735689600000L; // (optional) Default is 1735689600000L -> Jan 1, 2025
});
```

Both register the generator as a singleton. Invalid options throw when the generator is first resolved, not when it is
registered; resolve it once during startup if you want the app to fail fast.

> **Note:** `AddSnowspeck` and `AddSnowspeckUnsigned` configure the same `SnowflakeOptions`. If you call both in one
> container, both configure actions run for both generators, in the order you called them, so for any option set in
> both, the last call wins for both generators. They would then share a `DatacenterId`/`WorkerId` pair. To run a signed
> and an unsigned generator side by side, register at least one of them yourself with its own options:
>
> ```csharp
> builder.Services.AddSnowspeck(options => options.WorkerId = 1);
> builder.Services.AddSingleton<ISnowflakeGenerator<ulong>>(
>     new UnsignedSnowflakeService(new SnowflakeOptions { WorkerId = 2 }));
> ```

Once registered, resolve `ISnowflakeGenerator<long>` (or `ISnowflakeGenerator<ulong>` for the unsigned variant) via constructor injection:

```csharp
public class MyService
{
    private readonly ISnowflakeGenerator<long> _generator;

    public MyService(ISnowflakeGenerator<long> generator)
    {
        _generator = generator;
    }

    public void DoSomething()
    {
        long id = _generator.NextId();
    }
}
```

### Configuration Files

To read the options from `appsettings.json` (or any other configuration source), bind a section inside the configure
action. Options that the section leaves out keep their defaults:

```json
{
  "Snowspeck": {
    "DatacenterId": 1,
    "WorkerId": 1
  }
}
```

```csharp
builder.Services.AddSnowspeck(options => builder.Configuration.GetSection("Snowspeck").Bind(options));
```

---

### Decoding Snowflake Metadata

The generator supports decoding a Snowflake ID back into:

- `Timestamp` (Unix time in milliseconds when the ID was generated)
- `DatacenterId`
- `WorkerId`
- `Sequence`

```csharp
long id = generator.NextId();
var metadata = generator.Decode(id);

Console.WriteLine($"Timestamp: {metadata.Timestamp}");
Console.WriteLine($"Created at: {metadata.ToDateTimeOffset():u}");
Console.WriteLine($"DatacenterId: {metadata.DatacenterId}");
Console.WriteLine($"WorkerId: {metadata.WorkerId}");
Console.WriteLine($"Sequence: {metadata.Sequence}");
```

`SnowflakeMetadata` also offers `UtcDateTime`, `UnixSeconds`, `ToFriendlyString()`, and `<`, `>`, `<=`, `>=`
operators that compare timestamps.

`Decode` only gives correct results for IDs generated with the same `Epoch` **and** the same bit layout as the
generator that decodes them. It does not check this: an ID from another epoch or layout decodes to wrong values
without an error.

---

## Configurable Bit Layout

The sizes of the fields are configurable. The defaults are the layout above, so existing IDs are not affected:
if you do not set these options, nothing changes.

| Option           | Default | Valid values     | Meaning                                                             |
|------------------|---------|------------------|---------------------------------------------------------------------|
| `TimestampBits`  | `null`  | `null` or 1–63   | Timestamp size, which sets how long IDs last; `null` uses the bits that are left |
| `DatacenterBits` | 5       | 0–15             | `DatacenterId` can be 0 to 2^`DatacenterBits` − 1                   |
| `WorkerBits`     | 5       | 0–15             | `WorkerId` can be 0 to 2^`WorkerBits` − 1                           |
| `SequenceBits`   | 12      | 0–62             | Up to 2^`SequenceBits` IDs per millisecond per generator            |

Rules:

- All fields together may use **at most 63 bits**, for signed and unsigned IDs alike, so a custom layout always
  produces positive `long` values and the two implementations produce the same numbers.
- Without `TimestampBits`, the other three fields may use at most 62 bits, so at least 1 bit is left for the timestamp.
- `DatacenterBits` and `WorkerBits` can be at most 15, because `DatacenterId` and `WorkerId` are `short` values.
- A field can have 0 bits. Its ID must then be 0. With `SequenceBits = 0`, a generator issues 1 ID per millisecond.
- Invalid layouts, and `DatacenterId`/`WorkerId` values that do not fit their field, are rejected when the generator is
  created. See [Errors and Validation](#errors-and-validation).

### How long IDs last

The timestamp field holds the milliseconds since `Epoch`, so it lasts 2^`TimestampBits` milliseconds:

| Timestamp bits | Lasts         | Last date with the default epoch (2025-01-01) |
|----------------|---------------|-----------------------------------------------|
| 38             | ~8.7 years    | 2033-09-17                                    |
| 39             | ~17.4 years   | 2042-06-03                                    |
| 40             | ~34.8 years   | 2059-11-04                                    |
| 41             | ~69.7 years   | 2094-09-07                                    |
| 42             | ~139 years    | 2164-05-15                                    |
| 43             | ~279 years    | 2303-09-28                                    |
| 44             | ~558 years    | 2582-06-23                                    |

Once the clock passes the end of the timestamp field, `NextId()` throws a `SnowflakeClockException` instead of producing
IDs that are too large or out of order. A newer `Epoch` moves the end date forward, but never change the epoch of a
system that has already issued IDs.

How the limit is chosen:

| Your options                                              | Timestamp size                  | Limit enforced? |
|-----------------------------------------------------------|---------------------------------|-----------------|
| Nothing set (the default 12/5/5 sizes, no `TimestampBits`) | All remaining bits, as in earlier versions | No: signed IDs turn negative after ~69 years, unsigned IDs wrap after ~139 years |
| `TimestampBits` set                                       | `TimestampBits`                 | Yes             |
| Other sizes, no `TimestampBits`                           | 63 − the other three fields     | Yes             |

> **Watch out:** setting only `SequenceBits = 2` gives a 51-bit timestamp (63 − 2 − 5 − 5), so IDs still go up to 2⁶³.
> To keep IDs small, for example below 2⁵³ for JavaScript, also set `TimestampBits`, or make the four fields add up to
> the size you want.

### Choosing a layout

Each bit moved between fields doubles one capacity and halves another:

- **Timestamp:** how long IDs last (see above).
- **Datacenter + worker:** how many generators can run at the same time: 2^(`DatacenterBits` + `WorkerBits`).
  The split between them is only a naming convention; use `DatacenterBits = 0` if you only need worker IDs.
- **Sequence:** how many IDs one generator issues per millisecond: 2^`SequenceBits`. When a generator runs out, it
  waits (by spinning, without sleeping) for the next millisecond, so a small sequence limits throughput rather than
  causing errors. A larger sequence than your generators actually use gains nothing.

Some example layouts:

| Layout (timestamp/datacenter/worker/sequence) | Total bits | Generators | IDs per ms per generator | Lasts      | Use for                          |
|-----------------------------------------------|-----------:|-----------:|-------------------------:|------------|----------------------------------|
| 41/5/5/12 (default)                           | 63 (64 unsigned) | 1,024 |                    4,096 | ~69 years (signed), ~139 (unsigned) | General use              |
| 41/5/5/2                                      | 53         |      1,024 |                        4 | ~69 years  | JavaScript-safe, many generators |
| 41/0/8/4                                      | 53         |        256 |                       16 | ~69 years  | JavaScript-safe                  |
| 40/0/6/7                                      | 53         |         64 |                      128 | ~35 years  | JavaScript-safe, more throughput |
| 41/5/10/7                                     | 63         |     32,768 |                      128 | ~69 years  | Very many generators             |

For example, IDs that JavaScript can represent exactly (below 2⁵³), with 4 IDs per millisecond per generator:

```csharp
builder.Services.AddSnowspeck(options =>
{
    options.WorkerId = 1;
    options.TimestampBits = 41; // about 69 years
    options.DatacenterBits = 5;
    options.WorkerBits = 5;
    options.SequenceBits = 2;   // 41 + 5 + 5 + 2 = 53 bits
});
```

The same layout from `appsettings.json`:

```json
{
  "Snowspeck": {
    "WorkerId": 1,
    "TimestampBits": 41,
    "DatacenterBits": 5,
    "WorkerBits": 5,
    "SequenceBits": 2
  }
}
```

> **Important:** never change the layout (or the epoch) once IDs have been issued. IDs from different layouts can
> collide, and `Decode` only reads IDs correctly with the layout they were generated with. Every generator that writes
> to the same table or system must use the same epoch and layout.

---

## Clock Handling

Snowflake IDs rely on the system clock never going backwards. If it does (for example after an NTP correction):

- If it moves back by **at most** `MaxClockSkewMs` (default 10 ms), the generator waits for the clock to catch up.
- If it moves back by more, `NextId()` throws a `SnowflakeClockException` instead of risking duplicate IDs.
  The generator keeps working once the clock is correct again.

```csharp
builder.Services.AddSnowspeck(options =>
{
    options.WorkerId = 1;
    options.MaxClockSkewMs = 50; // tolerate up to 50 ms of backward clock movement
});
```

The epoch must not be in the future and must never change once IDs have been issued. If the clock reads earlier than
the epoch, `NextId()` throws a `SnowflakeClockException` that says so. A common cause is an epoch given in seconds,
microseconds or ticks instead of milliseconds.

---

## Using IDs in JavaScript / JSON

JavaScript numbers can only represent integers up to `Number.MAX_SAFE_INTEGER` (2⁵³ − 1 = 9,007,199,254,740,991)
exactly. With the default layout, Snowflake IDs are larger than that, so JavaScript clients (and anything that parses
JSON numbers as doubles) silently round them to a different ID. There are two solutions:

|                         | Send IDs as strings                        | Use a 53-bit layout                                  |
|-------------------------|--------------------------------------------|------------------------------------------------------|
| IDs per ms per generator | 4,096 (unchanged)                         | Fewer, for example 4 with 41/5/5/2 (see [layouts](#choosing-a-layout)) |
| Existing IDs            | Keep working                               | Only for new systems: never change the layout of a system that has issued IDs |
| JSON type               | String: clients must treat IDs as strings  | Number                                               |
| Database type           | Unchanged (`BIGINT`)                       | Unchanged (`BIGINT`)                                 |

If you mainly need IDs to be safe in JavaScript, sending them as strings is usually the better choice, because it keeps
the full throughput and works for IDs you have already issued. For example, with `System.Text.Json`:

```csharp
using System.Text.Json.Serialization;

public class Order
{
    [JsonNumberHandling(JsonNumberHandling.WriteAsString | JsonNumberHandling.AllowReadingFromString)]
    public long Id { get; set; }
}
```

Choose a [53-bit layout](#configurable-bit-layout) for a new system where IDs must be JSON numbers.

---

## Errors and Validation

Options are validated when a generator is created (with dependency injection: when it is first resolved). Every
`ArgumentOutOfRangeException` has its `ParamName` set to the name of the option.

| Exception                     | `ParamName`      | When                                                                      |
|-------------------------------|------------------|---------------------------------------------------------------------------|
| `ArgumentNullException`       | `options` / `timeProvider` | A constructor argument is `null`                                |
| `ArgumentOutOfRangeException` | `SequenceBits`   | `SequenceBits` is not 0–62, or, without `TimestampBits`, the sequence, worker and datacenter fields use more than 62 bits |
| `ArgumentOutOfRangeException` | `WorkerBits`     | `WorkerBits` is not 0–15                                                  |
| `ArgumentOutOfRangeException` | `DatacenterBits` | `DatacenterBits` is not 0–15                                              |
| `ArgumentOutOfRangeException` | `TimestampBits`  | `TimestampBits` is not `null` or 1–63, or all four fields add up to more than 63 bits |
| `ArgumentException`           | `options`        | A custom layout is used with a derived generator that does not support it (see [Extensibility](#extensibility)) |
| `ArgumentOutOfRangeException` | `DatacenterId`   | `DatacenterId` is negative or does not fit in `DatacenterBits`            |
| `ArgumentOutOfRangeException` | `WorkerId`       | `WorkerId` is negative or does not fit in `WorkerBits`                    |
| `ArgumentOutOfRangeException` | `MaxClockSkewMs` | `MaxClockSkewMs` is negative                                              |

Only the first problem found is reported. `null` arguments are checked first, then the layout sizes, then whether a
derived generator supports the layout, then `DatacenterId`, `WorkerId` and `MaxClockSkewMs`.

`NextId()` throws a `SnowflakeClockException` (an `InvalidOperationException`) when:

- the clock moved backwards by more than `MaxClockSkewMs` (see [Clock Handling](#clock-handling)),
- the clock reads earlier than `Epoch`, or
- the clock reads later than the timestamp field can hold (see [How long IDs last](#how-long-ids-last)).

---

## Testing

To control the timestamps a generator produces in tests, pass a `TimeProvider`, for example
`FakeTimeProvider` from the `Microsoft.Extensions.TimeProvider.Testing` package:

```csharp
var clock = new FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
var generator = new SignedSnowflakeService(new SnowflakeOptions { WorkerId = 1 }, clock);

long id = generator.NextId();
generator.Decode(id).ToDateTimeOffset(); // 2026-01-01T00:00:00Z
```

A generator issues at most 4096 IDs per millisecond (2^`SequenceBits` in general), so advance a fake clock (for example
with `clock.Advance(...)` or `clock.AutoAdvanceAmount`) when a test needs more than that. Otherwise `NextId()` waits for
a millisecond that never comes. With a small sequence (for example the 2-bit sequence of a JavaScript-safe layout),
that happens after only a few IDs.

The `AddSnowspeck` registrations always use the system clock, even when a `TimeProvider` is registered in the container.
To use a custom clock with dependency injection, register the generator yourself:

```csharp
builder.Services.AddSingleton<ISnowflakeGenerator<long>>(sp => new SignedSnowflakeService(
    new SnowflakeOptions { WorkerId = 1 },
    sp.GetRequiredService<TimeProvider>()));
```

---

## Extensibility

`SignedSnowflakeService` and `UnsignedSnowflakeService` are built on `SnowflakeServiceBase<TId>`. Derive from it to
change how IDs are composed and parsed, where the time comes from (`GetCurrentTimestamp`), or how clock skew is
handled (`HandleClockSkew`, `WaitForNextMillisOffset`).

The base class exposes the configured layout through the protected `Layout` property (a `SnowflakeLayout`), with the
field sizes, shifts and masks:

```csharp
public sealed class MyGenerator(SnowflakeOptions options) : SnowflakeServiceBase<long>(options)
{
    // Opt in to layouts other than the default. Read Layout, not the constants, to compose and parse IDs.
    protected override bool SupportsCustomLayouts => true;

    protected override long ComposeId(long timestampOffset, short datacenterId, short workerId, long sequence) =>
        (timestampOffset << Layout.TimestampShift)
        | ((long)datacenterId << Layout.DatacenterShift)
        | ((long)workerId << Layout.WorkerShift)
        | sequence;

    protected override SnowflakeMetadata ParseId(long id, long epoch) => new(
        (id >> Layout.TimestampShift) + epoch,
        (short)((id >> Layout.DatacenterShift) & Layout.DatacenterMask),
        (short)((id >> Layout.WorkerShift) & Layout.WorkerMask),
        id & Layout.SequenceMask);
}
```

The protected constants (`SequenceBits`, `WorkerBits`, `DatacenterBits`, `SequenceMask`, `WorkerShift`, `DcShift`,
`TsShift`) are still there, but they describe only the default layout. A derived class that uses them keeps working
with the default sizes, and with `TimestampBits`, which moves no field. With other sizes, the base class constructor
throws an `ArgumentException` unless the derived class overrides `SupportsCustomLayouts` to return `true`, so a
generator written for the fixed layout cannot silently produce wrong IDs. `SupportsCustomLayouts` is read by the base
class constructor, so an override must return a constant.

The timestamp limit, the sequence and the clock handling are handled by the base class, so a derived class gets them
for any layout.

### Have an idea or feature request? Feel free to open an issue.

---

## Upgrading

### From 1.1 or 1.0

Nothing to do. The public API only gains additions, and with the default options IDs keep exactly the same bit layout,
values and behavior, so IDs created by earlier versions decode identically and new IDs keep increasing after the upgrade.
Your own classes derived from `SnowflakeServiceBase<TId>` keep compiling and working.

To use a custom layout, see [Configurable Bit Layout](#configurable-bit-layout). Only use one for a new system, or for
new IDs that never mix with existing ones.

See the [changelog](CHANGELOG.md) for every change.

---

## Compatibility

- **Frameworks:** the package contains builds for .NET 8, .NET 10 and .NET 11, and works on later versions. .NET 8 is
  out of support from Microsoft since November 2026; Snowspeck still supports it, so upgrading Snowspeck never forces a
  framework upgrade.
- **Dependencies:** only `Microsoft.Extensions.Options` 8.0.0 or later, so Snowspeck never forces other package upgrades.
- **Binary compatibility:** the assembly version stays 1.0.0.0 across 1.x releases, so code compiled against any 1.x
  release keeps working with a newer one without recompiling.
- **API compatibility:** every build checks the public API against the previous release, so 1.x releases only add to
  it.
- **Trimming and Native AOT:** supported.

---

## License

Licensed under the [MIT License](LICENSE).  
© 2025 Tiago Ferreira Alves
