using System;
using System.Collections.Generic;
using Pulse.Integrations.SongCore;
using Pulse.Scripting;
using IPA.Loader;
using SiraUtil.Logging;
using Zenject;
using HiveRange = Hive.Versioning.VersionRange;

namespace Pulse.Integrations;

internal sealed class IntegrationManager : IInitializable, IDisposable
{
    internal sealed class Status
    {
        public Status(ModIntegration integration) => Integration = integration;
        public ModIntegration Integration { get; }
        public string Api => Integration.Api;
        public string PluginId => Integration.PluginId;
        public bool Available { get; set; }
        public string? Reason { get; set; }
    }

    private readonly SiraLog _log;
    private readonly List<Status> _statuses = new();

    public IntegrationManager(SiraLog log)
    {
        _log = log;
        _statuses.Add(new Status(new SongCoreIntegration()));
    }

    public IReadOnlyList<Status> Statuses => _statuses;

    public void Initialize()
    {
        foreach (var status in _statuses) Activate(status);
    }

    public void Dispose()
    {
        foreach (var status in _statuses)
        {
            if (!status.Available) continue;
            ModApis.Unregister(status.Api);
            try
            {
                status.Integration.Shutdown();
            }
            catch (Exception e)
            {
                _log.Warn($"Integration {status.Api}: shutdown failed: {e.Message}");
            }
            status.Available = false;
        }
    }

    private void Activate(Status status)
    {
        var integration = status.Integration;
        var plugin = PluginManager.GetPluginFromId(integration.PluginId);
        if (plugin == null)
        {
            status.Reason = $"{integration.PluginId} is not installed or not enabled";
            _log.Debug($"Integration {integration.Api}: {status.Reason}.");
            return;
        }
        if (!HiveRange.TryParse(integration.VersionRange, out var range) || !range.Matches(plugin.HVersion))
        {
            status.Reason = $"{integration.PluginId} {plugin.HVersion} is not a supported version ({integration.VersionRange})";
            _log.Warn($"Integration {integration.Api}: {status.Reason}.");
            return;
        }
        try
        {
            ModApis.Register(integration.Api, integration.CreateApi(), "Pulse");
            status.Available = true;
            status.Reason = null;
            _log.Info($"Integration {integration.Api} active ({integration.PluginId} {plugin.HVersion}).");
        }
        catch (Exception e)
        {
            status.Reason = $"failed to start: {e.GetType().Name}: {e.Message}";
            _log.Error($"Integration {integration.Api}: {status.Reason}");
        }
    }
}
