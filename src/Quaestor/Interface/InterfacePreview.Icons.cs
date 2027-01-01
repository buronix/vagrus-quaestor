using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.UI;

namespace VagrusQuaestor;

internal sealed partial class InterfacePreview
{
    private readonly Dictionary<string, AsyncOperationHandle<Sprite>> iconHandles = new(StringComparer.Ordinal);
    private readonly List<(string Address, RawImage Image, float Size)> pendingIcons = new();

    /**
        <summary>Requests a native faction sprite for the current campaign interface.</summary>
    */
    private void LoadFactionIcon(Faction faction, RawImage image, float size = 24)
    {
        try
        {
            LoadCampaignIcon(faction.iconLoader?.AssetKey, image, size);
        }
        catch (Exception error) { ReportInterfaceReadError($"icon {faction.GetUID()}", error); }
    }

    /**
        <summary>Retains native sprites independently of the game's market and journal views.</summary>
    */
    private void LoadCampaignIcon(string address, RawImage image, float size)
    {
        image.enabled = false;
        image.raycastTarget = false;
        if (string.IsNullOrEmpty(address)) return;
        try
        {
            if (!iconHandles.TryGetValue(address, out var handle) || !handle.IsValid())
            {
                // One owned reference per address keeps every displayed icon valid across native view changes.
                handle = Addressables.LoadAssetAsync<Sprite>((Il2CppSystem.Object)address);
                iconHandles[address] = handle;
            }
            if (handle.IsDone) DrawCampaignIcon(address, image, size, handle);
            else pendingIcons.Add((address, image, size));
        }
        catch (Exception error) { ReportInterfaceReadError($"icon {address}", error); }
    }

    private void UpdateCampaignIcons()
    {
        for (int i = pendingIcons.Count - 1; i >= 0; i--)
        {
            var (address, image, size) = pendingIcons[i];
            bool valid = iconHandles.TryGetValue(address, out var handle) && handle.IsValid();
            if (valid && image != null && !handle.IsDone) continue;
            pendingIcons.RemoveAt(i);
            if (valid && image != null) DrawCampaignIcon(address, image, size, handle);
        }
    }

    private void DrawCampaignIcon(string address, RawImage image, float size, AsyncOperationHandle<Sprite> handle)
    {
        try
        {
            if (handle.Status == AsyncOperationStatus.Succeeded)
                DrawInlineSprite(image, handle.Result, size);
            else
                ReportInterfaceReadError($"icon {address}", new InvalidOperationException("The native icon could not be loaded."));
        }
        catch (Exception error) { ReportInterfaceReadError($"icon {address}", error); }
    }

    /**
        <summary>Releases campaign icon references when leaving the campaign.</summary>
    */
    private void ReleaseCampaignIcons()
    {
        pendingIcons.Clear();
        foreach (var handle in iconHandles.Values)
        {
            if (handle.IsValid()) Addressables.Release(handle);
        }
        iconHandles.Clear();
    }
}
