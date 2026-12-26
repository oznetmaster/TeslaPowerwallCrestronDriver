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

The original `RefreshToken` identifier remains masked and persistent, with SDK usage context `Data` for driver-maintained authorization. `NewRefreshToken` is the masked, optional installer prompt and is not persisted. A blank prompt retains the current authorization, while entering a replacement updates the persistent data. Reopening or submitting an older installer form after a token rotation must retain the latest token. A changed Fleet Client ID still requires matching new authorization.

Synthetic tests exercise those paths for all three connection modes, legacy saved settings, token rotation, and a fresh controller receiving the settings again. The final workstation lifecycle suite passed 214 tests with six live-site tests skipped; the 33 configuration tests and the net472 driver build passed.

Private isolated host probes were imported on Home 4.012.0194 and an SDK-compatible Early Access processor. Home rejected commissioning with a driver initialization error. A paired full-driver probe with the stock SDK configuration controller and the Tesla refresh loop disabled failed the same way on the Early Access processor. The installed device inventories were verified unchanged and the processor leases released. The comparison does not establish the cause of the initialization failure. Validation of Home's actual configuration review flag and in-place upgrade remains pending. Keep the historical 2.0.0 reconfiguration guidance until the candidate has passed those host tests. No live Tesla authorization was used in the tests.
