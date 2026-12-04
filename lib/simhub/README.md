# SimHub reference assemblies

The plugin compiles against these six files. They are SimHub's, not ours, so git ignores them and they are not in the repo. Put them here before building:

- `tools/install-from-source.ps1` copies any that are missing from the SimHub folder it installs into.
- The release workflow extracts them from the SimHub 9.13.8 installer on SimHub's GitHub releases, checks each file against the SHA-256 in the table below, and copies them here.
- On any other machine, copy them from a SimHub folder by hand.

The table lists the files from the official SimHub 9.13.8 installer, which releases are built against. `tools/install-from-source.ps1` warns when the installed `SimHub.Plugins.dll` or either WebView2 file has a different version, or when SimHub has no `WebView2Loader.dll`.

The WebView2 files are Microsoft's, from the WebView2 SDK that SimHub bundles. The sign-in window uses them. .NET Framework will not load a different version of these strong-named files, so if a SimHub update brings a newer WebView2, the window stops working until they are replaced here and the table is updated. The plugin does not use `Microsoft.Web.WebView2.WinForms.dll`, so it is not here.

| File | Version | SHA-256 |
| --- | --- | --- |
| `SimHub.Plugins.dll` | 1.0.9824.35426 | `e73a6729155e2ccaae1308c83caba7f1b1d737675e8d6a0f282032797f2d82a4` |
| `GameReaderCommon.dll` | 1.0.0.0 | `ec0202f5cce75766376de15ae592f931a9c216b029134f39247670fed2841d31` |
| `SimHub.Logging.dll` | 1.0.0.0 | `17e331a05bf738a0745954bf0bda6d119df4ace397cae3990985c92c0a5df196` |
| `log4net.dll` | 2.0.15.0 | `1d45a6afa38f0b10814063f2a42e6efce45752853667650e765844b8566b3332` |
| `Microsoft.Web.WebView2.Core.dll` | 1.0.3595.46 | `50e9c2f516e2f05c4d8ee925018314353b5f8198795f2222a4d433bddfece078` |
| `Microsoft.Web.WebView2.Wpf.dll` | 1.0.3595.46 | `d6d5e8142ca92fede970f132eb1ce8eff99225e5289989db0ab0aea83585d850` |

The plugin project references them with `Private` set to false, so the build never copies them into its output and `tools/install-from-source.ps1` never copies them into SimHub. SimHub loads its own copies. `Newtonsoft.Json` is SimHub's too: the plugin compiles against the NuGet package and leaves SimHub's 13.0.x copy as the one that loads.

To build releases against a different SimHub, change `SIMHUB_VERSION` in `.github/workflows/release.yml` and update the table with that version's files.
