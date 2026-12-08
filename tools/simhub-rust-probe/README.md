# SimHub Rust probe

A throwaway test tool for [Load a Rust library inside SimHub on the gaming PC](https://github.com/soend/wrc-rival-overlay/issues/35). It is not part of the plugin and this branch is never merged.

It is a small SimHub plugin, `RivalTowerProbe.dll`, that loads a Rust library, `rival_probe.dll`, and reports how the library behaves inside SimHub's process. The steps for the gaming PC are in the ticket.

## What is here

- `rust/` is the Rust library. It has plain calls, text in both directions, a telemetry-style struct, an HTTP server on `127.0.0.1:28123` with a one-second ticker that calls back into C#, one HTTPS request, and four failure tests.
- `plugin/` is the SimHub plugin, for .NET Framework 4.8 and built as AnyCPU. It loads the 32-bit or 64-bit library by its full path, runs the safe checks when SimHub starts it, and has a button for each of the other tests.
- `dist/simhub-rust-probe.zip` is the build that goes onto the gaming PC.

The report is `%LOCALAPPDATA%\RivalTowerProbe\probe.log`. The Windows user name and the computer name are replaced in it before a line is written.

## Build

On the Linux machine, with Rust, cargo-xwin and the .NET SDK:

```
cd rust
RUSTFLAGS="-C target-feature=+crt-static" cargo xwin build --release --target i686-pc-windows-msvc --xwin-arch x86,x86_64
RUSTFLAGS="-C target-feature=+crt-static" cargo xwin build --release --target x86_64-pc-windows-msvc --xwin-arch x86,x86_64
cd ../plugin
dotnet build -c Release
```

The zip holds `RivalTowerProbe.dll`, `RivalTowerProbe/x86/rival_probe.dll` and `RivalTowerProbe/x64/rival_probe.dll`. The plugin needs SimHub's own files in `lib/simhub`, as the real plugin does.
