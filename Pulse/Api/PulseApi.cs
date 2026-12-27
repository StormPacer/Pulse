using System;
using System.Collections.Generic;
using Pulse.Scripting;

namespace Pulse.Api;

public static class PulseApi
{
    public static string Version => Plugin.VersionString;

    public static void RegisterApi(string name, object api) => ModApis.Register(name, api, CallerName());

    public static bool UnregisterApi(string name) => ModApis.Unregister(name);

    public static bool IsApiRegistered(string name) => ModApis.IsRegistered(name);

    public static void Emit(string eventName, IDictionary<string, object?>? payload = null)
    {
        if (string.IsNullOrEmpty(eventName)) throw new ArgumentException("Event name is required.", nameof(eventName));
        ModApis.QueueEvent(eventName, payload);
    }

    private static string CallerName()
    {
        try
        {
            return new System.Diagnostics.StackFrame(2).GetMethod()?.DeclaringType?.Assembly.GetName().Name ?? "unknown";
        }
        catch (Exception)
        {
            return "unknown";
        }
    }
}
