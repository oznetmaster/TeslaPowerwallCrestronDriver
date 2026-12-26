# TeslaPowerwallCrestronDriver 2.0.10

- Preserve the saved Tesla authorization and existing configuration when the installer opens or saves driver settings. Legacy refresh tokens migrate to a separate persistent authorization data field, and subsequent Tesla token rotations update that data field.
- The installer refresh-token field opens blank. Leave it blank to retain working authorization, or enter a replacement token when deliberately changing authorization.
- Use TeslaPowerwallLibrary 2.6.1 in the driver and local provisioning tool, including reconnect, Fleet retry/caching and TEDAPI telemetry compatibility fixes for gateway firmware 27.2.0. Update YamlDotNet to 18.1.2 and retain System.Text.Json and Microsoft.Bcl.AsyncInterfaces 10.0.16.

## Installation

Upload the package from the [GitHub release](https://github.com/oznetmaster/TeslaPowerwallCrestronDriver/releases/tag/v2.0.10) or the matching NuGet distribution, then update the existing driver in Crestron Home Setup or Configure Pro. Crestron Home displays version 2.0.010.0000.

Update the existing instance to retain its room assignment, programming, saved settings and working authorization. Leave the refresh-token field blank unless replacing the authorization intentionally.
