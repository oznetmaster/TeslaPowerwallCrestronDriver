// Copyright © 2026 Neil Colvin.
// Licensed under the MIT License with Commons Clause. See LICENSE file in the project root for full license information.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Crestron.DeviceDrivers.EntityModel;
using Crestron.DeviceDrivers.EntityModel.Data;
using Crestron.DeviceDrivers.EntityModel.Logging;
using Crestron.DeviceDrivers.SDK;
using Crestron.DeviceDrivers.SDK.EntityModel;
using Crestron.DeviceDrivers.SDK.EntityModel.Attributes;
using Crestron.DeviceDrivers.SDK.EntityModel.Data;
using Crestron.SimplSharp;

using TeslaPowerwall;

using TeslaPowerwallLibrary;
using TeslaPowerwallLibrary.Cloud;
using TeslaPowerwallLibrary.Models;

namespace TeslaPowerwall.CrestronDriver;

/// <summary>
/// Root Crestron Home Entity V2 Tesla Powerwall driver. Connects to a Tesla cloud API or an independent local endpoint via
/// <see cref="TeslaPowerwallLibrary.Powerwall"/> to monitor and control a single Powerwall energy site.
/// </summary>
/// <remarks>
/// This class is split across several partial-class files, grouped by concern:
/// <list type="bullet">
/// <item><description><c>PowerwallDriver.cs</c> (this file): construction, configuration, disposal, and shared helpers.</description></item>
/// <item><description><c>PowerwallDriver.Properties.cs</c>: Entity Model property declarations.</description></item>
/// <item><description><c>PowerwallDriver.Commands.cs</c>: Entity Model commands and events.</description></item>
/// <item><description><c>PowerwallDriver.Refresh.cs</c>: background polling, Tesla cloud communication, and Energy/Impact history logic.</description></item>
/// </list>
/// </remarks>
public sealed partial class TeslaPowerwallDriver : ReflectedAttributeDriverEntity
	{
	private const int DEFAULT_REFRESH_INTERVAL_SECONDS = 60;
	private const int MINIMUM_REFRESH_INTERVAL_SECONDS = 30;
	private const int MAXIMUM_REFRESH_INTERVAL_SECONDS = 3600;

	// Statically-declared row count for the Energy page's per-sub-period breakdown (see EnergyBreakdownVisible
	// and BuildEnergyRows): the schema has no repeating/templated row control, so every row from 1 to this
	// count is declared as its own set of properties/UI controls, and BuildEnergyRows hides whichever ones
	// the currently selected period does not need. 24 covers the largest case (Day -> 24 hourly rows).
	private const int ENERGY_ROW_COUNT = 24;

	private readonly DriverControllerLogger _logger;
	private readonly LibraryLogger _libraryLogger;
	private readonly string _logControllerId;
	private readonly UiDefinitionProperty _uiDefinition;
	private readonly object _syncLock = new ();
	private readonly object _stateLock = new ();
	private readonly SemaphoreSlim _connectionGate = new (1, 1);

	private CancellationTokenSource _refreshCancellationTokenSource;
	private int _refreshInProgress;
	private readonly SemaphoreSlim _refreshWake = new (0, 1);
	private TeslaPowerwallLibrary.Powerwall _client;
	private TeslaPowerwallLibrary.Powerwall _historyClient;
	private System.Security.Cryptography.RSA _localSigningKey;
	private LocalConnectionSettings _local = new ();
	private LocalConnectionSettings _pendingLocal = new ();
	private DateTimeOffset _nextHistoryRefresh;
	private string _lastHistorySelection = string.Empty;
	private bool IsLocal => _local.IsLocal;
	private int PollIntervalSeconds => IsLocal ? _local.IntervalSeconds : _refreshIntervalSeconds;
	private bool CanControl => !IsLocal || _local.AllowControl;
	private bool SupportsGridSettings => !IsLocal || _local.Protocol != PowerwallLocalProtocol.Gateway;
	private bool HasHistory => !IsLocal || (_local.UseCloudHistory && !string.IsNullOrWhiteSpace (_refreshToken) && IsNumericSiteId (_siteId));
	private string _siteName = string.Empty;

	// The actual calendar date/time that currently defines the Energy/Impact period being displayed (not
	// an offset or count). Reinterpreted under whichever period type (Day/Week/Month/Year) is currently
	// selected, so switching period types deliberately does not reset it: the same underlying date just
	// becomes the containing week/month/year, and so on.
	private DateTimeOffset _energyPeriodAnchorDate = DateTimeOffset.Now;
	private DateTimeOffset _impactPeriodAnchorDate = DateTimeOffset.Now;

	// True while the Energy/Impact page is following the live current period (e.g. today, for Day) rather
	// than a historical one the user navigated back to. Set explicitly by navigation - Back always leaves
	// the current period, Forward returns to it once it is reached - rather than inferred by comparing the
	// anchor date to "now" on every refresh, which cannot tell "still live, a new day just began" apart
	// from "deliberately parked on a past date" once the calendar bucket rolls over. While true, the anchor
	// date is re-pinned to DateTimeOffset.Now on every refresh so Today/This Week/etc. track real time
	// across a normal midnight rollover with no other special-cased handling.
	private bool _energyPeriodIsCurrent = true;
	private bool _impactPeriodIsCurrent = true;

	private string _clientId = string.Empty;
	private string _refreshToken = string.Empty;
	private string _siteId = string.Empty;
	private int _refreshIntervalSeconds = DEFAULT_REFRESH_INTERVAL_SECONDS;

	private string _pendingClientId = string.Empty;
	private string _pendingRefreshToken = string.Empty;
	private string _pendingSiteId = string.Empty;
	private int _pendingRefreshIntervalSeconds = DEFAULT_REFRESH_INTERVAL_SECONDS;

	// Sticky "last known state" trackers used to fire the one-shot transition events below only on a
	// genuine edge (not on every poll while a condition remains true, and not on the very first poll
	// after startup/reconnect, when there is no established baseline to compare against).
	private bool? _gridBackupActive;
	private bool? _stormWatchActive;
	private bool? _batteryReserveLowActive;
	private bool? _batteryFullyChargedActive;

	// True when a Client ID has been configured, meaning the driver connects via the Tesla Fleet API rather
	// than the Tesla Owner API cloud flow. The Fleet API does not support Storm Watch, so this also drives
	// whether the Storm Watch UI/command is exposed (see StormWatchVisible and PowerwallDriver.Commands.cs).
	private bool IsFleetApi => !string.IsNullOrWhiteSpace (_clientId);

	/// <summary>
	/// Initializes a new instance of the <see cref="TeslaPowerwallDriver"/> class.
	/// </summary>
	/// <param name="creationArgs">The Crestron runtime creation arguments.</param>
	/// <param name="resources">The driver implementation resources resolved by the SDK.</param>
	public TeslaPowerwallDriver (DriverControllerCreationArgs creationArgs, DriverImplementationResources resources)
		: base (DriverController.RootControllerId)
		{
		_logger = creationArgs.Logger;
		_logControllerId = creationArgs.DriverId;
		_libraryLogger = new LibraryLogger (
			 level => _logger?.IsEnabled (_logControllerId, level) == true,
			 (level, message) => _logger?.Log (_logControllerId, level, message));

		var configurationArgs = DataDrivenConfigurationControllerArgs.FromResources (creationArgs, resources, ControllerId);
		ConfigurationController = new PowerwallConfigurationController (configurationArgs, ApplyConfigurationItems);

		_uiDefinition = UiDefinitionProperty.LoadFromDirectoryIfExists (creationArgs.DriverDataDirectoryPath, resources.InitLogger, LogEntryLevel.Error);
		if (_uiDefinition != null)
			{
			AddProperty (this, UiDefinitionProperty.Name, _uiDefinition);
			}

		try
			{
			AddCommand (this, ExtensionDoCommandExecutor.CommandName, new ExtensionDoCommandExecutor (GetCommand, resources.Logger));
			AddCommand (this, ExtensionSetPropertyValueExecutor.CommandName, new ExtensionSetPropertyValueExecutor (GetCommand, resources.Logger));
			}
		catch (Exception ex)
			{
			LogWarning ("Failed to register extension UI command helpers: " + ex.Message);
			}

		DeviceLabel = "Tesla Powerwall";
		TileDisplay = "--";
		TileIcon = "icBatteryLow";
		BatteryLevelDisplay = "--";
		OperationModeDisplay = "--";
		SolarPowerDisplay = "--";
		GridPowerDisplay = "--";
		LoadPowerDisplay = "--";
		GridExportModeDisplay = "--";
		SiteNameDisplay = "--";
		StatusSummary = "Waiting for configuration";
		BackupReservePercent = 0;
		GridChargingEnabled = false;
		OperationMode = "self_consumption";
		GridExportMode = "battery_ok";
		StormWatchEnabled = false;
		StormWatchVisible = true;
		ControlsEnabled = true;
		GridSettingsVisible = true;
		HistoryVisible = true;
		ConnectionDisplay = "Waiting for configuration";
		EnergyPeriod = "day";
		EnergyPeriodOffsetFormat = BuildPeriodOffsetText (HistoryPeriod.Day, _energyPeriodAnchorDate, isCurrentPeriod: true);
		EnergyPeriodOffsetVisible = true;
		EnergyPeriodForwardEnabled = false;
		EnergyType = "solar";
		EnergyPeriodLabel = "--";
		EnergyValueDisplay = "--";
		EnergyDetailDisplay = "--";
		EnergySummaryDisplay = "--";
		EnergyContentEnabled = true;
		EnergyBreakdownVisible = false;
		ApplyEnergyRows (Array.Empty<(string, string, string)> ());
		ImpactPeriod = "day";
		ImpactPeriodOffsetFormat = BuildPeriodOffsetText (HistoryPeriod.Day, _impactPeriodAnchorDate, isCurrentPeriod: true);
		ImpactPeriodOffsetVisible = true;
		ImpactPeriodForwardEnabled = false;
		ImpactPeriodLabel = "--";
		SelfPoweredPercent = 0;
		ImpactHomeUsageDisplay = "--";
		ImpactGridUsageDisplay = "--";
		ImpactSummaryDisplay = "--";
		ImpactContentEnabled = true;

		TryPublishUiDefinition ();
		}

	/// <summary>Gets the controller that persists installer settings and rotated tokens.</summary>
	internal PowerwallConfigurationController ConfigurationController
		{
		get;
		}

	/// <inheritdoc/>
	public override void Dispose ()
		{
		lock (_stateLock)
			{
			if (_disposed)
				return;
			_disposed = true;
			}
		StopRefreshLoop ();
		base.Dispose ();
		}

	private ConfigurationItemErrors ApplyConfigurationItems (
		DataDrivenConfigurationController.ApplyConfigurationAction action,
		string stepId,
		IDictionary<string, DriverEntityValue?> values)
		{
		if (action == DataDrivenConfigurationController.ApplyConfigurationAction.ClearValues)
			{
			StopRefreshLoop ();
			_local = new LocalConnectionSettings ();
			_pendingLocal = new LocalConnectionSettings ();
			_clientId = string.Empty;
			_refreshToken = string.Empty;
			_siteId = string.Empty;
			_refreshIntervalSeconds = DEFAULT_REFRESH_INTERVAL_SECONDS;
			_pendingClientId = string.Empty;
			_pendingRefreshToken = string.Empty;
			_pendingSiteId = string.Empty;
			_pendingRefreshIntervalSeconds = DEFAULT_REFRESH_INTERVAL_SECONDS;
			_siteName = string.Empty;
			_gridBackupActive = null;
			_stormWatchActive = null;
			_batteryReserveLowActive = null;
			_batteryFullyChargedActive = null;
			SetUnavailableState ("Configuration cleared");
			return null;
			}

		// ClientId is optional and selects the authentication mode: when provided, the driver connects via the
		// Tesla Fleet API and RefreshToken must be a Fleet API refresh token; when blank, the driver uses the
		// Tesla Owner API cloud flow and RefreshToken must be an Owner API refresh token.
		// AccessToken is intentionally not configured: PowerwallOptions.AccessToken/FleetApiAccessToken is optional,
		// and the library obtains (and, in NoCloudTokenPersistence/NoFleetApiTokenPersistence mode, only ever
		// surfaces via CloudTokensRefreshed) a fresh access token from RefreshToken alone on every connect, so
		// RefreshToken is the only credential the driver needs.
		string suppliedClientId = GetString (values, "ClientId");
		string suppliedRefreshToken = GetString (values, PowerwallConfigurationController.AuthorizationId);
		string siteId = GetString (values, "SiteId") ?? _pendingSiteId;
		int refreshInterval = GetInteger (values, "RefreshIntervalSeconds") ?? _pendingRefreshIntervalSeconds;

		string clientId = suppliedClientId ?? _pendingClientId;

		// Owner API and Fleet API refresh tokens are not interchangeable, and Fleet API refresh tokens are
		// themselves scoped to the specific application (Client ID) that requested them. Any change to the
		// Client ID - whether it is newly added, removed, or replaced with a different one - therefore
		// invalidates whatever refresh token was previously cached: it belonged to the prior mode/application
		// and cannot simply be carried forward, so a fresh RefreshToken must be supplied in this same update.
		bool clientIdChanged = !string.Equals (_clientId ?? string.Empty, clientId ?? string.Empty, StringComparison.Ordinal);
		string refreshToken = clientIdChanged ? suppliedRefreshToken : (suppliedRefreshToken ?? _pendingRefreshToken);
		if (clientIdChanged && !string.IsNullOrEmpty (_refreshToken) && string.Equals (refreshToken, _refreshToken, StringComparison.Ordinal))
			refreshToken = null;

		_pendingClientId = clientId ?? string.Empty;
		_pendingRefreshToken = refreshToken ?? string.Empty;
		_pendingSiteId = siteId ?? string.Empty;
		_pendingRefreshIntervalSeconds = refreshInterval;

		var errors = new Dictionary<string, string> (StringComparer.OrdinalIgnoreCase);
		_pendingLocal = _pendingLocal.Merge (values, errors);
		if ((!_pendingLocal.IsLocal || _pendingLocal.UseCloudHistory) && string.IsNullOrWhiteSpace (refreshToken))
			{
			errors["RefreshToken"] = clientIdChanged
				? "The Client ID changed; the cached refresh token no longer applies. Enter a new refresh token for the new mode."
				: "Tesla refresh token is required.";
			}

		if (_pendingLocal.IsLocal && _pendingLocal.UseCloudHistory && !IsNumericSiteId (siteId))
			{
			errors["SiteId"] = "For optional cloud history, enter the numeric site ID belonging to this local Powerwall. Disable cloud history for local-only access.";
			}
		if (GetString (values, "RefreshIntervalSeconds") is string rawInterval && !string.IsNullOrWhiteSpace (rawInterval) &&
			!int.TryParse (rawInterval, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
			{
			errors["RefreshIntervalSeconds"] = "Enter a whole number of seconds.";
			}

		if (refreshInterval < MINIMUM_REFRESH_INTERVAL_SECONDS || refreshInterval > MAXIMUM_REFRESH_INTERVAL_SECONDS)
			{
			errors["RefreshIntervalSeconds"] = "Refresh interval must be between 30 and 3600 seconds.";
			}

		if (errors.Count > 0)
			{
			return new ConfigurationItemErrors (errors, "Correct the configuration values and retry.");
			}

		StopRefreshLoop ();
		_local = _pendingLocal;
		_nextHistoryRefresh = DateTimeOffset.MinValue;
		_lastHistorySelection = string.Empty;
		_gridBackupActive = null;
		_stormWatchActive = null;
		_batteryReserveLowActive = null;
		_batteryFullyChargedActive = null;
		SetUnavailableState ("Connecting");
		_clientId = clientId ?? string.Empty;
		_refreshToken = refreshToken;
		_siteId = siteId ?? string.Empty;
		_refreshIntervalSeconds = refreshInterval;
		_siteName = string.Empty;
		SiteNameDisplay = "--";
		UpdateConnectionPresentation ();

		StartRefreshLoop ();
		return null;
		}

	private void UpdateConnectionPresentation ()
		{
		StormWatchVisible = !IsLocal && !IsFleetApi;
		ControlsEnabled = CanControl;
		GridSettingsVisible = SupportsGridSettings;
		HistoryVisible = HasHistory;
		RefreshNowVisible = !IsLocal;
		ConnectionDisplay = IsLocal
			? _local.Connection + " | " + _local.Host + " | " + _local.IntervalSeconds + " seconds"
			: (IsFleetApi ? "Fleet" : "Owner") + " | " + _refreshIntervalSeconds + " seconds";
		}

	private static string GetString (IDictionary<string, DriverEntityValue?> values, string key)
		{
		if (values == null || !values.TryGetValue (key, out DriverEntityValue? value) || !value.HasValue)
			{
			return null;
			}

		return value.Value.ToString ();
		}

	private static int? GetInteger (IDictionary<string, DriverEntityValue?> values, string key)
		{
		string raw = GetString (values, key);
		if (string.IsNullOrWhiteSpace (raw))
			{
			return null;
			}

		return int.TryParse (raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) ? parsed : null;
		}

	private void SetAndNotify (string propertyId, string value, ref string backingField)
		{
		value ??= string.Empty;
		lock (_stateLock)
			{
			if (string.Equals (backingField, value, StringComparison.Ordinal))
				{
				return;
				}

			backingField = value;
			}

		NotifyPropertyChanged (propertyId, new DriverEntityValue (value));
		}

	private void SetAndNotify (string propertyId, bool value, ref bool backingField)
		{
		lock (_stateLock)
			{
			if (backingField == value)
				{
				return;
				}

			backingField = value;
			}

		NotifyPropertyChanged (propertyId, new DriverEntityValue (value));
		}

	private void SetAndNotify (string propertyId, int value, ref int backingField)
		{
		lock (_stateLock)
			{
			if (backingField == value)
				{
				return;
				}

			backingField = value;
			}

		NotifyPropertyChanged (propertyId, new DriverEntityValue (value));
		}

	private void TryPublishUiDefinition ()
		{
		if (_uiDefinition == null)
			{
			return;
			}

		DriverEntityValue? uiDefinitionValue = _uiDefinition.GetValue (null, null);
		if (uiDefinitionValue.HasValue)
			{
			NotifyPropertyChanged (UiDefinitionProperty.Name, uiDefinitionValue.Value);
			}
		}

	[Conditional ("DEBUG")]
	private void DebugLog (string message) => LogInformation (message);

	private void LogWarning (string message) => _logger?.Log (_logControllerId, LogEntryLevel.Warning, message);

	private void LogError (string message) => _logger?.Log (_logControllerId, LogEntryLevel.Error, message);

	private void LogInformation (string message) => _logger?.Log (_logControllerId, LogEntryLevel.Info, message);
	}
