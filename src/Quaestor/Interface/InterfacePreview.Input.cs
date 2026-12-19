using System;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;
using Vagrus;

namespace VagrusQuaestor;

internal sealed partial class InterfacePreview
{
    private int escapeFrame = -1;
    private int pointerFrame = -1;
    private bool pointerCaptured;
    private bool blockMapPointer;

    /**
        <summary>Installs input ownership hooks to keep pointer and modal events from reaching the map under Quaestorium.</summary>
    */
    private void InstallInputGuards(Harmony harmony)
    {
        PatchInput(harmony, typeof(Map), "CameraZoomByWheel", nameof(BeforeMapPointer));
        PatchInput(harmony, typeof(Map), "CameraZoomByTouch", nameof(BeforeMapPointer));
        PatchInput(harmony, typeof(Map), "CameraPositionByClick", nameof(BeforeMapPointer));
        PatchInput(harmony, typeof(Map), "CameraPositionByDrag", nameof(BeforeMapDrag));
        PatchInput(harmony, typeof(Game), "GetMouseScroll", nameof(BeforeNativeMouseScroll), typeof(bool), typeof(bool));
        PatchInput(harmony, typeof(MainCamera), "ChangeZoom", nameof(BeforeWheelZoom), typeof(float));
        PatchInput(harmony, typeof(Node), "IsInputEnabled", nameof(BeforeMapPointer), typeof(bool));
        PatchInput(harmony, typeof(ChartUI), "ZoomIn", nameof(BeforeMapPointer), typeof(float));
        PatchInput(harmony, typeof(ChartUI), "ZoomOut", nameof(BeforeMapPointer), typeof(float));
        PatchInput(harmony, typeof(ChartUI), "Drag", nameof(BeforeChartDrag));
        PatchInput(harmony, typeof(ChartUI), "UpdateDrag", nameof(BeforeChartDrag));
        PatchInput(harmony, typeof(ChartUI), "IsMouseOverChart", nameof(BeforeMapPointer));
        PatchInput(harmony, typeof(ChartUI), "HandleButtonClick", nameof(BeforeMapPointer), typeof(Button));
        PatchInput(harmony, typeof(Game), "GetMouseDownSafe", nameof(BeforeRouteMouseDown), typeof(int));
        PatchInput(harmony, typeof(Game), "GetKeyDownSafe", nameof(BeforeRouteKeys), typeof(string), typeof(bool));
        PatchInput(harmony, typeof(Game), "GetKeyDownSafe", nameof(BeforeRouteKeys), typeof(KeyCode), typeof(bool));
        PatchInput(harmony, typeof(Game), "GetKeyDownSafe", nameof(BeforeRouteKeys), typeof(KeyType), typeof(bool), typeof(bool));
        PatchInput(harmony, typeof(Game), "GetKeyUpSafe", nameof(BeforeRouteKeys), typeof(KeyType), typeof(bool));
        PatchInput(harmony, typeof(Game), "GetKeySafe", nameof(BeforeRouteKeys), typeof(KeyType), typeof(bool));
        PatchInput(harmony, typeof(Game), "IsEscapeSafe", nameof(BeforeEscape), typeof(bool), typeof(bool), typeof(UIShortcutKey));
        PatchInput(harmony, typeof(Game), "IsCloseSafe", nameof(BeforeEscape), typeof(bool), typeof(bool));
    }

    private void PatchInput(Harmony harmony, Type type, string method, string prefix, params Type[] parameters)
    {
        try
        {
            var target = AccessTools.DeclaredMethod(type, method, parameters)
                ?? throw new MissingMethodException(type.FullName, method);
            harmony.Patch(target, prefix: new HarmonyMethod(typeof(InterfacePreview), prefix));
        }
        catch (Exception error) { ReportInterfaceReadError($"input guard {type.Name}.{method}", error); }
    }

    private static bool BeforeMapPointer()
    {
        var preview = active;
        if (preview == null || preview.failed) return true;
        try { return !preview.BlockMapPointer(); }
        catch (Exception error)
        {
            preview.ReportInterfaceReadError("map pointer ownership", error);
            return true;
        }
    }

    // The overlay's ScrollRects receive the wheel from Unity's EventSystem, independently of this game input reader.
    private static bool BeforeNativeMouseScroll(bool __1, ref float __result)
    {
        if (!OwnsRouteModalInput() && (__1 || BeforeMapPointer())) return true;
        __result = 0;
        return false;
    }

    private static bool BeforeWheelZoom() => Input.mouseScrollDelta.y == 0 || BeforeMapPointer();

    private static bool OwnsRouteModalInput() => active is { failed: false, RouteLibraryModal: true } &&
        active.root != null && active.root.gameObject.activeInHierarchy;

    private static bool BeforeRouteKeys() => !OwnsRouteModalInput();

    private static bool BeforeRouteMouseDown() => !OwnsRouteModalInput() && BeforeMapPointer();

    private static bool BeforeMapDrag(Map __instance)
    {
        if (BeforeMapPointer()) return true;
        __instance.cameraDrag = false;
        return false;
    }

    private static bool BeforeChartDrag(ChartUI __instance)
    {
        if (BeforeMapPointer()) return true;
        __instance.drag = false;
        return false;
    }

    /**
        <summary>Determines whether the pointer lies over an active mod window or interaction surface.</summary>
    */
    private bool BlockMapPointer()
    {
        if (root == null || !root.gameObject.activeInHierarchy) return false;
        if (pointerFrame == Time.frameCount) return blockMapPointer;
        pointerFrame = Time.frameCount;
        bool hover = OwnsTooltipPointer() || launchers != null && launchers.GetComponent<CanvasGroup>().blocksRaycasts &&
            RectTransformUtility.RectangleContainsScreenPoint(launchers, Input.mousePosition);
        bool held = false;
        bool pressed = false;
        for (int button = 0; button < 3; button++)
        {
            held |= Input.GetMouseButton(button);
            pressed |= Input.GetMouseButtonDown(button);
        }
        blockMapPointer = hover || pointerCaptured;
        // Keep ownership through release so the map cannot receive the end of a control or scrollbar drag.
        pointerCaptured = held && (pointerCaptured || pressed && hover);
        return blockMapPointer;
    }

    /**
        <summary>Closes the active mod dialog before native Escape handling when the mod owns the current interaction.</summary>
    */
    private static bool BeforeEscape(ref bool __result)
    {
        var preview = active;
        if (preview == null || preview.failed) return true;
        try
        {
            if (!preview.HandleEscape()) return true;
            __result = false;
            return false;
        }
        catch (Exception error)
        {
            preview.ReportInterfaceReadError("Escape", error);
            return true;
        }
    }

    private bool HandleEscape()
    {
        if (escapeFrame == Time.frameCount) return true;
        bool topVisible = quaestoriumOpen && quaestorium != null && quaestorium.gameObject.activeInHierarchy;
        bool cursusVisible = cursusOpen && cursus != null && cursus.gameObject.activeInHierarchy;
        if ((!topVisible && !cursusVisible) || !Input.GetKeyDown(KeyCode.Escape) ||
            caravan == null || NativeModalIsOpen(caravan)) return false;

        escapeFrame = Time.frameCount;
        if (routePrompt != null) CloseOverlay(ref routePrompt);
        else if (selectorOverlay != null) CloseOverlay(ref selectorOverlay);
        else if (managerOverlay != null) CloseOverlay(ref managerOverlay);
        else if (topVisible && TradeRefreshInProgress) return true;
        else if (topVisible && marketDestinationPicker != null) CloseMarketDestinationPicker();
        else if (topVisible)
        {
            ToggleQuaestorium();
            SetVisible(quaestorium, false);
        }
        else if (marketPicker != null) ClosePicker();
        else
        {
            ToggleCursus();
            SetVisible(cursus, false);
        }
        return true;
    }
}
