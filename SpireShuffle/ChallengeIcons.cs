using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using RuntimeBridge;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.sts2.Core.Nodes.TopBar;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace SpireShuffle;

// History normally uses a unique file for every boss. Elites have only a
// common icon. Resolve both image and outline without changing the record.
[HarmonyPatch(typeof(ImageHelper), "GetRoomIconSuffix")]
internal static class HistoryIcon
{
    [HarmonyPrefix]
    private static bool Before(MapPointType __0, RoomType __1, ModelId? __2, ref string? __result)
    {
        if (__0 != MapPointType.Boss || __1 != RoomType.Boss || __2 == null ||
            !Encounters.Pool(RoomType.Elite).Any(e => e.Id == __2)) return true;
        __result = "elite";
        return false;
    }
}

[HarmonyPatch(typeof(NBossMapPoint), nameof(NBossMapPoint._Ready))]
internal static class EliteMarker
{
    // The vanilla node already supports flat placeholder images and will
    // continue to handle hover, input, travel colors and double bosses.
    [HarmonyPostfix]
    private static void After(NBossMapPoint __instance, IRunState ____runState, Node2D ____spineSprite,
        ref bool ____usesSpine, ref TextureRect ____placeholderImage, ref TextureRect ____placeholderOutline)
    {
        if (!Challenges.UsesEliteFinale(____runState)) return;
        var icon = __instance.GetNodeOrNull<TextureRect>("%PlaceholderImage");
        var outline = __instance.GetNodeOrNull<TextureRect>("%PlaceholderOutline");
        if (icon == null || outline == null) return;
        if (!GameApi.Paths(MapPointType.Elite, out string face, out string edge)) return;
        var front = ResourceLoader.Load<Texture2D>(face);
        var border = ResourceLoader.Load<Texture2D>(edge);
        if (front == null || border == null) return;
        ____placeholderImage = icon;
        ____placeholderOutline = outline;
        ____usesSpine = false;
        ____spineSprite.Visible = false;
        icon.Texture = front;
        outline.Texture = border;
        icon.SelfModulate = __instance.State is MapPointState.Traveled or MapPointState.Travelable
            ? ____runState.Act.MapTraveledColor : ____runState.Act.MapUntraveledColor;
        outline.SelfModulate = ____runState.Act.MapBgColor;
        icon.Visible = outline.Visible = true;
    }

    internal static void Show(TextureRect? icon, TextureRect? outline)
    {
        if (icon == null || outline == null) return;
        icon.Texture = ResourceLoader.Load<Texture2D>(ImageHelper.GetRoomIconPath(MapPointType.Elite, RoomType.Elite, null)!);
        outline.Texture = ResourceLoader.Load<Texture2D>(ImageHelper.GetRoomIconOutlinePath(MapPointType.Elite, RoomType.Elite, null)!);
    }
}

[HarmonyPatch]
internal static class BlitzMarker
{
    [HarmonyTargetMethod]
    private static System.Reflection.MethodBase? Target() => GameApi.IconUpdate();
    [HarmonyPostfix]
    private static void After(object __instance, IRunState ____runState, TextureRect ____icon, TextureRect ____outline)
    {
        if (GameApi.Point?.GetValue(__instance) is MapPoint { PointType: MapPointType.Boss } && Challenges.UsesEliteFinale(____runState))
            EliteMarker.Show(____icon, ____outline);
    }
}

[HarmonyPatch(typeof(NTopBarBossIcon), nameof(NTopBarBossIcon.RefreshBossIcon))]
internal static class ElitePreview
{
    [HarmonyPostfix]
    private static void After(NTopBarBossIcon __instance, IRunState ____runState, TextureRect ____bossIcon, TextureRect ____bossIconOutline,
        TextureRect? ____secondBossIcon, TextureRect? ____secondBossIconOutline)
    {
        if (!Challenges.UsesEliteFinale(____runState)) return;
        EliteMarker.Show(____bossIcon, ____bossIconOutline);
        EliteMarker.Show(____secondBossIcon, ____secondBossIconOutline);
        // Earlier releases only have the icon fields. Keep the native
        // hover code on those builds rather than requiring a newer field.
        if (typeof(NTopBarBossIcon).GetField("_hoverTips", System.Reflection.BindingFlags.Instance |
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)?.GetValue(__instance)
                is not List<IHoverTip> tips) return;
        var map = ____runState.Map;
        var first = map.BossMapPoint;
        var second = map.SecondBossMapPoint;
        if (second != null && ____runState.CurrentMapPoint == first)
        {
            first = second;
            second = null;
        }

        var challenge = Challenges.For(____runState);
        LocString Tip(string suffix)
        {
            var loc = new LocString("static_hover_tips", (second == null ? "BOSS." : "DOUBLE_BOSS.") + suffix);
            var encounter = Challenges.Select(challenge, ____runState, RoomType.Boss, first.coord)!;
            loc.Add(second == null ? "BossName" : "BossName1", encounter.Title);
            if (second != null)
                loc.Add("BossName2", Challenges.Select(challenge, ____runState, RoomType.Boss, second.coord)!.Title);
            return loc;
        }
        tips.Clear();
        tips.Add(new HoverTip(Tip("title"), Tip("description")));
    }
}
