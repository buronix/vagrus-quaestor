using System;
using HarmonyLib;
using UnityEngine;

namespace VagrusQuaestor;

internal sealed partial class InterfacePreview
{
    private Action<Tooltip> hideNativeTooltip;

    /**
        <summary>Suppresses native tooltips only while the mod owns the pointer interaction.</summary>
    */
    private void InstallTooltipGuard(Harmony harmony)
    {
        try
        {
            var show = AccessTools.DeclaredMethod(typeof(Tooltip), "ShowTooltip", Type.EmptyTypes)
                ?? throw new MissingMethodException(nameof(Tooltip), "ShowTooltip");
            var hide = AccessTools.DeclaredMethod(typeof(Tooltip), "Hide", Type.EmptyTypes)
                ?? throw new MissingMethodException(nameof(Tooltip), "Hide");
            hideNativeTooltip = AccessTools.MethodDelegate<Action<Tooltip>>(hide);
            harmony.Patch(show, prefix: new HarmonyMethod(typeof(InterfacePreview), nameof(BeforeNativeTooltip)));
            log.LogInfo("QUAESTOR_INTERFACE native tooltip guard installed");
        }
        catch (Exception error)
        {
            hideNativeTooltip = null;
            log.LogWarning($"QUAESTOR_INTERFACE native tooltip guard unavailable: {error}");
        }
    }

    private static bool BeforeNativeTooltip(Tooltip __instance)
    {
        var preview = active;
        if (preview == null || preview.failed || preview.hideNativeTooltip == null) return true;
        try
        {
            if (!preview.OwnsTooltipPointer()) return true;
            preview.hideNativeTooltip(__instance);
            return false;
        }
        catch (Exception error)
        {
            preview.hideNativeTooltip = null;
            preview.log.LogWarning($"QUAESTOR_INTERFACE native tooltip guard stopped: {error}");
            return true;
        }
    }

    /**
        <summary>Checks the active overlay and tooltip hit areas without modifying the game's tooltip state.</summary>
    */
    private bool OwnsTooltipPointer()
    {
        if (RouteLibraryModal && root != null && root.gameObject.activeInHierarchy) return true;
        if (quaestoriumOpen && quaestorium != null && quaestorium.gameObject.activeInHierarchy) return true;
        if (!cursusOpen || cursus == null || !cursus.gameObject.activeInHierarchy) return false;
        return dragFrom >= 0 || RectTransformUtility.RectangleContainsScreenPoint(cursus, Input.mousePosition);
    }
}
