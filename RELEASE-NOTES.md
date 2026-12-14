# TeslaPowerwallCrestronDriver 2.0.10

- Use TeslaPowerwallLibrary 2.6.0 in the driver and provisioning tool. The driver embeds System.Text.Json and Microsoft.Bcl.AsyncInterfaces 10.0.16.
- Incorporate the library’s reconnect and telemetry fixes since the previous public driver build.

## Installation

Upload the package from the [GitHub release](https://github.com/oznetmaster/TeslaPowerwallCrestronDriver/releases/tag/v2.0.10) or the matching NuGet distribution, then update the existing driver in Crestron Home Setup or Configure Pro. Crestron Home displays version 2.0.010.0000.

Update the existing instance to retain its room assignment, programming and saved settings.
