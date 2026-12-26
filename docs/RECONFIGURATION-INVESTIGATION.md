# Reconfiguration investigation

These post-2.0.0 experiments characterize the Crestron SDK configuration state machine. They do not change the released driver or promise that Crestron Home retains configuration through an update.

## Method

`ConfigurationReconfigurationTests` loads the actual driver manifest into `DelegateDataDrivenConfigurationController`. Its callback records values and actions but never creates a Powerwall client. All credentials are synthetic. The fixture uses the same NUnit source on the desktop SDK harness and the processor test package.

The tests call the public SDK entry points: `ApplyConfiguration`, `GetAllConfigurationValues`, `GetFirstConfigurationStep` and `ApplyConfigurationStep`. They do not infer SDK behavior from calls to the driver's private configuration callback.

## Findings

| Scenario | SDK result |
| --- | --- |
| Restore the previous four cloud fields, with Owner or Fleet selected | Existing fields remain available; newly introduced defaults are not automatically persisted. |
| Export and restore those fields into a fresh controller | The supplied values survive the round trip. |
| Apply only a changed cloud polling interval | The omitted token is retained. |
| Explicitly submit a blank token | The SDK stores the blank. Driver-level credential validation is separate. |
| Restart the first configuration step | Stored values are cleared and the SDK invokes `ClearValues`. The masked token is absent, not just visually hidden. |
| Restart with local credentials and permissions present | The same reset clears those fields for Cloud, Gateway and Signed LAN configurations. |
| Copy a snapshot before restarting, then explicitly combine it with the new form defaults | The complete form can be applied successfully for synthetic Owner and Fleet configurations. |

The released driver responds to `ClearValues` by stopping its refresh loop and clearing active and pending configuration. On an installed 2.0.9 driver, requesting the first configuration step reproduced the configuration reset. The processor also marked the refresh-token field for review after a successful authorization update.

## Configuration preservation change

`PowerwallConfigurationController` retains the stored settings when Home requests the first installer step and builds the returned step from the current SDK values. The separate static step template avoids invoking `ClearValues` against the live driver. Existing partial updates and the single-step installer form use the same validation and persistence path.

The original `RefreshToken` identifier retains the masked, persistent `Generic.Prompt` metadata used by existing installations. Its installer field opens blank. The separate masked, persistent `AuthorizationData` item uses SDK usage context `Data` and holds the active authorization. An existing saved `RefreshToken` migrates to that item on first configuration replay. Subsequent rotations update only `AuthorizationData`; the old installer value remains for configuration compatibility. A blank installer prompt retains current authorization, while entering a replacement updates the persistent data. Reopening or submitting an older installer form after a token rotation retains the latest token. A changed Fleet Client ID still requires matching new authorization.

Synthetic tests exercise those paths for all three connection modes, legacy saved settings, token rotation, and a fresh controller receiving the settings again. The final workstation lifecycle suite passed 214 tests with six live-site tests skipped; the 33 configuration tests and the net472 driver build passed.

## Installed processor validation

Two private probe packaging errors initially prevented commissioning. The unmerged probe contained the compiler-generated `RefSafetyRulesAttribute`, which the Crestron runtime rejected. The merged probe used a private assembly name while relying on the SDK's conventional embedded JSON lookup; the manifest resource therefore resolved to null. The standard merged-assembly patch and an explicit resource path in the private probe resolved these errors.

Testing on the development Early Access processor showed that changing the existing `RefreshToken` item's usage context to `Data` worked for fresh installations, but Home flagged that item again after an in-place update and reload. Keeping the original installer metadata and introducing `AuthorizationData` resolved this migration-specific behavior.

The final private probe used the real driver configuration controller and Fleet refresh callback with the Tesla network loop disabled. The legacy package 0.0.006.0000 was configured, rotated a synthetic token, and updated in place to private package 0.0.009.0000 (SHA-256 `B3D8302112AB006F733C18EBB705BE1F21A97F079C597604800A3366A09C464D`). A second synthetic rotation exercised the new internal authorization item. Reopening retained the Client ID, site ID and polling interval. Saving a polling interval change from 60 to 120 seconds with the installer token blank preserved the second rotated token. A targeted reload retained all these values and the review fields stayed clear immediately after migration, after save, after reload and after reopening. The temporary driver was removed, the baseline device inventory verified and the processor lease released.

The legacy review flag was originally observed on Home 4.012.0194. The synthetic legacy rotation did not reproduce that flag on the Early Access development processor. The migration and subsequent reload were verified on the latter with synthetic authorization; no live Tesla credential or operational Powerwall was used.
