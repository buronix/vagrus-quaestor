using System;
using System.IO;
using System.Reflection;
using BepInEx;
using BepInEx.Unity.IL2CPP;

namespace VagrusQuaestor;

internal sealed partial class InterfacePreview
{
    private bool duxUnavailableLogged;

    /**
        <summary>Invokes the optional Dux settlement API once for a departure when integration is enabled.</summary>
    */
    private void SetDuxDepartureDestination(string origin, string destination)
    {
        try
        {
            if (!ReadMenuToggle("DuxIntegration")) return;
            var chainloader = IL2CPPChainloader.Instance;
            object plugin = null;
            if (chainloader != null && chainloader.Plugins.TryGetValue("local.vagrus.route-navigator.diagnostics", out var dux))
                plugin = dux.Instance;
            var select = plugin?.GetType().GetMethod("TrySelectDestination", BindingFlags.Public | BindingFlags.Instance,
                binder: null, types: new[] { typeof(string) }, modifiers: null);
            if (select?.ReturnType != typeof(bool))
            {
                if (!duxUnavailableLogged)
                {
                    duxUnavailableLogged = true;
                    log.LogWarning("QUAESTOR_DUX integration requires Dux 0.7.1 or later.");
                }
                return;
            }

            var setDestination = (Func<string, bool>)select.CreateDelegate(typeof(Func<string, bool>), plugin);
            if (setDestination(destination))
                log.LogInfo($"QUAESTOR_DUX departure={origin} destination={destination}");
        }
        catch (Exception error) { ReportInterfaceReadError("setting the Dux departure destination", error); }
    }

    /**
        <summary>Reads the current user setting from the optional Mod Configuration Menu configuration.</summary>
    */
    private static bool ReadMenuToggle(string key)
    {
        string path = Path.Combine(Paths.GameRootPath, "Mods", "VagrusQuaestor", "settings.cfg");
        if (!File.Exists(path)) return false;
        foreach (string line in File.ReadLines(path))
        {
            int equals = line.IndexOf('=');
            if (equals > 0 && line[..equals].Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
                return bool.TryParse(line[(equals + 1)..].Trim(), out bool enabled) && enabled;
        }
        return false;
    }
}
