using System;
using System.Collections.Generic;
using Dalamud.Game.Inventory;
using DalamudMCP.Mcp;
using Lumina.Excel.Sheets;
using Newtonsoft.Json.Linq;

namespace DalamudMCP.Tools;

/// <summary>
/// Inventory bag and equipment views. Read-only: the GameInventory service already
/// exposes item names resolved lazily, so the tools cap results to keep responses small.
/// </summary>
internal static class InventoryTools
{
    private const int MaxItems = 200;

    public static void Register(ToolRegistry registry, GameServices svc)
    {
        registry.Add(
            "get_inventory",
            "Get inventory bags or equipped gear",
            "Items in the four player inventory bags (section=bags, default) or currently equipped gear (section=equipment).",
            Json.SchemaWithEnum("section", new[] { "bags", "equipment" }, "Inventory section (default bags).", false),
            args =>
            {
                var section = args["section"] is null ? "bags" : args.Value<string>("section");
                return section switch
                {
                    "bags" => Inventory(svc),
                    "equipment" => Equipment(svc),
                    _ => throw new ToolException("section must be one of: bags, equipment"),
                };
            });
    }

    private static JObject Inventory(GameServices svc)
    {
        if (!svc.ClientState.IsLoggedIn)
            return NotAvailable;

        var items = new JArray();
        foreach (var container in new[]
                 {
                     GameInventoryType.Inventory1,
                     GameInventoryType.Inventory2,
                     GameInventoryType.Inventory3,
                     GameInventoryType.Inventory4,
                 })
        {
            foreach (var slot in svc.GameInventory.GetInventoryItems(container))
            {
                if (slot.IsEmpty || slot.ItemId == 0) continue;
                items.Add(new JObject
                {
                    ["itemId"] = slot.ItemId,
                    ["baseItemId"] = slot.BaseItemId,
                    ["name"] = ItemName(svc, slot.BaseItemId),
                    ["quantity"] = slot.Quantity,
                    ["isHq"] = slot.IsHq,
                    ["container"] = container.ToString(),
                    ["slot"] = slot.InventorySlot,
                });
                if (items.Count >= MaxItems) return Paged(items, MaxItems, true);
            }
        }

        return Paged(items, items.Count, false);
    }

    private static JObject Equipment(GameServices svc)
    {
        if (!svc.ClientState.IsLoggedIn)
            return NotAvailable;

        var equipment = new JArray();
        foreach (var slot in svc.GameInventory.GetInventoryItems(GameInventoryType.EquippedItems))
        {
            if (slot.IsEmpty || slot.ItemId == 0) continue;
            var materiaCount = 0;
            foreach (var materia in slot.Materia) if (materia != 0) materiaCount++;
            equipment.Add(new JObject
            {
                ["itemId"] = slot.ItemId,
                ["baseItemId"] = slot.BaseItemId,
                ["name"] = ItemName(svc, slot.BaseItemId),
                ["levelItem"] = svc.Sheet<Item>().GetRowOrDefault(slot.BaseItemId)?.LevelItem.RowId,
                ["quantity"] = slot.Quantity,
                ["isHq"] = slot.IsHq,
                ["slot"] = slot.InventorySlot,
                ["condition"] = slot.Condition,
                ["spiritbondOrCollectability"] = slot.SpiritbondOrCollectability,
                ["glamourId"] = slot.GlamourId,
                ["materiaCount"] = materiaCount,
            });
        }

        return new JObject
        {
            ["count"] = equipment.Count,
            ["equipment"] = equipment,
        };
    }

    private static string? ItemName(GameServices svc, uint itemId)
    {
        if (itemId == 0) return null;
        try
        {
            return svc.Sheet<Item>().GetRowOrDefault(itemId)?.Name.ExtractText();
        }
        catch
        {
            return null;
        }
    }

    private static JObject Paged(JArray items, int count, bool truncated) => new()
    {
        ["count"] = count,
        ["truncated"] = truncated,
        ["items"] = items,
    };

    private static JObject NotAvailable => new()
    {
        ["available"] = false,
        ["reason"] = "not logged in",
    };
}
