using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.UI;

namespace VagrusQuaestor;

internal sealed partial class InterfacePreview
{
    private readonly Dictionary<string, AsyncOperationHandle<Sprite>> factionIcons = new(StringComparer.Ordinal);
    private readonly List<(string Address, RawImage Image)> pendingFactionIcons = new();

    /**
        <summary>Requests the native faction sprite and binds it when the asynchronous asset load completes.</summary>
    */
    private void LoadFactionIcon(Faction faction, RawImage image)
    {
        try
        {
            string address = faction.iconLoader?.AssetKey;
            if (string.IsNullOrEmpty(address)) return;
            if (!factionIcons.TryGetValue(address, out var handle) || !handle.IsValid())
            {
                // Retain a separate reference so closing the Journal can release its copy safely.
                handle = Addressables.LoadAssetAsync<Sprite>((Il2CppSystem.Object)address);
                factionIcons[address] = handle;
            }
            if (handle.IsDone) DrawFactionIcon(address, image, handle);
            else pendingFactionIcons.Add((address, image));
        }
        catch (Exception error) { ReportInterfaceReadError($"icon {faction.GetUID()}", error); }
    }

    private void UpdateFactionIcons()
    {
        for (int i = pendingFactionIcons.Count - 1; i >= 0; i--)
        {
            var (address, image) = pendingFactionIcons[i];
            bool valid = factionIcons.TryGetValue(address, out var handle) && handle.IsValid();
            if (valid && image != null && !handle.IsDone) continue;
            pendingFactionIcons.RemoveAt(i);
            if (valid && image != null) DrawFactionIcon(address, image, handle);
        }
    }

    private void DrawFactionIcon(string address, RawImage image, AsyncOperationHandle<Sprite> handle)
    {
        try
        {
            if (handle.Status == AsyncOperationStatus.Succeeded)
                DrawInlineSprite(image, handle.Result, 24);
            else
                ReportInterfaceReadError($"faction icon {address}", new InvalidOperationException("The native icon could not be loaded."));
        }
        catch (Exception error) { ReportInterfaceReadError($"faction icon {address}", error); }
    }

    /**
        <summary>Releases icon handles when the corresponding view no longer owns them.</summary>
    */
    private void ReleaseFactionIcons()
    {
        pendingFactionIcons.Clear();
        foreach (var handle in factionIcons.Values)
        {
            if (handle.IsValid()) Addressables.Release(handle);
        }
        factionIcons.Clear();
    }
}
