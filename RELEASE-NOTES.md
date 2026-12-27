# TeslaPowerwallCrestronDriver 2.0.10

- Preserve the saved Tesla authorization and existing configuration when the installer opens or saves driver settings. Legacy refresh tokens migrate to a separate persistent authorization data field, and subsequent Tesla token rotations update that data field.
- The installer refresh-token field opens blank. Leave it blank to retain working authorization, or enter a replacement token when deliberately changing authorization.
- Use TeslaPowerwallLibrary 2.6.1 in the driver and local provisioning tool, including reconnect, Fleet retry/caching and TEDAPI telemetry compatibility fixes for gateway firmware 27.2.0. Update YamlDotNet to 18.1.2 and retain System.Text.Json and Microsoft.Bcl.AsyncInterfaces 10.0.16.

## Installation

Upload the package from the [GitHub release](https://github.com/oznetmaster/TeslaPowerwallCrestronDriver/releases/tag/v2.0.10) or the matching NuGet distribution, then update the existing driver in Crestron Home Setup or Configure Pro. Crestron Home displays version 2.0.010.0000.

Update the existing instance to retain its room assignment, programming and saved settings.

### Required one-time configuration save

After updating an existing configured driver to 2.0.10, open its configuration and save it once. Crestron Home may flag the refresh-token setting for review while it registers the new persistent authorization field.

1. Open the existing Powerwall driver configuration in Crestron Home Setup or Configure Pro.
2. Keep all existing settings. **Leave the Tesla Refresh Token field blank** when the existing authorization is working.
3. Save the configuration to complete the authorization migration and clear the review flag.
4. Confirm that the driver returns online and displays fresh Tesla readings.

The driver automatically reuses the saved authorization when the refresh-token field is blank. Enter a new token only when intentionally authorizing a new account or application, or replacing a revoked credential. This one-time save was verified on a Crestron Home processor by confirming live telemetry and then reloading the driver with the saved authorization.
