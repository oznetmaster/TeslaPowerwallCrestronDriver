// Copyright (c) 2026 Neil Colvin.
// Licensed under the MIT License with Commons Clause. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;

using Crestron.DeviceDrivers.EntityModel;
using Crestron.DeviceDrivers.EntityModel.Data;
using Crestron.DeviceDrivers.EntityModel.Data.DeviceConfiguration;
using Crestron.DeviceDrivers.SDK.EntityModel;

namespace TeslaPowerwall.CrestronDriver;

/// <summary>
/// Maintains the single installer configuration step without resetting the stored values
/// when Home opens the step again. The SDK controller still validates, stores and reports
/// configuration values and changes.
/// </summary>
internal sealed class PowerwallConfigurationController : IDriverConfigurationController
	{
	internal const string AuthorizationId = "AuthorizationData";
	internal const string ReplacementId = "RefreshToken";

	private readonly DataDrivenConfigurationController _inner;
	private readonly Lazy<ConfigurationStep> _template;

	internal PowerwallConfigurationController (DataDrivenConfigurationControllerArgs args,
		DelegateDataDrivenConfigurationController.ApplyConfigurationItemValuesFunc apply)
		{
		_inner = new DelegateDataDrivenConfigurationController (args, apply, null, null);
		// The SDK's GetFirstConfigurationStep resets its values and invokes ClearValues.
		// Obtain the static single-step metadata from a separate controller without live values.
		_template = new Lazy<ConfigurationStep> (() =>
			new DelegateDataDrivenConfigurationController (args, (_, _, _) => null, null, null).GetFirstConfigurationStep ()
			?? throw new InvalidOperationException ("Powerwall configuration step is missing."));
		}

	public event EventHandler<ConfigurationItemsUpdatedEventArgs> ConfigurationItemsUpdated
		{
		add => _inner.ConfigurationItemsUpdated += value;
		remove => _inner.ConfigurationItemsUpdated -= value;
		}

	public event EventHandler<ConfigurationListChangedEventArgs> ConfigurationListChanged
		{
		add => _inner.ConfigurationListChanged += value;
		remove => _inner.ConfigurationListChanged -= value;
		}

	public event EventHandler<StatusChangedEventArgs> StatusChanged
		{
		add => _inner.StatusChanged += value;
		remove => _inner.StatusChanged -= value;
		}

	public ConfigurationValueCollection GetAllConfigurationValues () => _inner.GetAllConfigurationValues ();
	public DriverControllerStatus GetStatus () => _inner.GetStatus ();

	public ConfigurationStep GetFirstConfigurationStep ()
		{
		var existing = _inner.GetAllConfigurationValues ().ConfigurationSettings;
		var template = _template.Value;
		return new ConfigurationStep (template.Id, template.ConfigurationItems.Select (item =>
			{
			var value = item.Value;
			string current = item.Id == ReplacementId ? null :
				existing.TryGetValue (item.Id, out string saved) ? saved : value.CurrentValue;
			return new ConfigurationItem (item.Id, item.UsageContext, item.ValueType, item.Availability,
				item.UsageContextGroupId, item.Title, item.Description, item.Required,
				new ConfigurationItemValue (value.DefaultValue, current, value.CurrentValueDisplayOverride,
					value.Persistent, value.Masked, value.ReadOnly, value.AvailableValues,
					value.HasRange, value.MinValue, value.MaxValue));
			}));
		}

	public ApplyConfigurationResult ApplyConfiguration (IDictionary<string, string> values)
		{
		var normalized = new Dictionary<string, string> (values ?? new Dictionary<string, string> (), StringComparer.Ordinal);
		var stored = _inner.GetAllConfigurationValues ().ConfigurationSettings;
		bool hasAuthorization = stored.TryGetValue (AuthorizationId, out string current) && !string.IsNullOrWhiteSpace (current);
		bool hasReplacement = normalized.TryGetValue (ReplacementId, out string replacement) && !string.IsNullOrWhiteSpace (replacement);
		bool hasIncomingAuthorization = normalized.TryGetValue (AuthorizationId, out string incoming) && !string.IsNullOrWhiteSpace (incoming);
		if (hasAuthorization)
			{
			// Once internal authorization exists, an installer form or startup replay must not
			// overwrite it with stale hidden data or the original stored installer token.
			normalized.Remove (AuthorizationId);
			if (hasReplacement && (!stored.TryGetValue (ReplacementId, out string prior) || replacement != prior))
				normalized[AuthorizationId] = replacement;
			}
		else if (!hasIncomingAuthorization && hasReplacement)
			// Legacy installations have only the installer field. The SDK persists the new
			// internal value and subsequent refresh notifications use that value exclusively.
			normalized[AuthorizationId] = replacement;
		if (!hasReplacement)
			normalized.Remove (ReplacementId);
		var result = _inner.ApplyConfiguration (normalized);
		if (result.ConfigurationErrorsByItemId.TryGetValue (AuthorizationId, out string error))
			{
			var errors = new Dictionary<string, string> (result.ConfigurationErrorsByItemId);
			errors.Remove (AuthorizationId);
			errors[ReplacementId] = error;
			return ApplyConfigurationResult.Create (result.RemainingConfigurationItemsToSet, result.InvalidConfigurationItemIdsReceived, errors);
			}
		return result;
		}

	public ApplyConfigurationStepResult ApplyConfigurationStep (string stepId, IDictionary<string, string> values)
		{
		if (stepId != _template.Value.Id)
			return ApplyConfigurationStepResult.Create (GetFirstConfigurationStep (), Array.Empty<string> (),
				Array.Empty<KeyValuePair<string, string>> (), "Unknown Powerwall configuration step.");
		// The driver has one step and no conditional transitions. Applying it as a flat
		// configuration preserves omitted fields and avoids the SDK's wizard reset path.
		var result = ApplyConfiguration (values);
		bool complete = result.ConfigurationErrorsByItemId.Count == 0 && result.InvalidConfigurationItemIdsReceived.Count == 0 && result.RemainingConfigurationItemsToSet.Count == 0;
		return ApplyConfigurationStepResult.Create (complete ? null : GetFirstConfigurationStep (), result.InvalidConfigurationItemIdsReceived,
			result.ConfigurationErrorsByItemId, complete ? null : "Correct the configuration values and retry.");
		}

	internal void NotifyValuesChanged (IEnumerable<KeyValuePair<string, DriverEntityValue?>> values) => _inner.NotifyValuesChanged (values);

	public void SetTransportImplementation (TransportTx tx, Action<string, Action<string>> subscribe, Action<string, Action<string>> unsubscribe)
		=> _inner.SetTransportImplementation (tx, subscribe, unsubscribe);

	public void UnsetTransportImplementation () => _inner.UnsetTransportImplementation ();
	}
