using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Rooms;

namespace RewardPredictorMod;

public static class InteractiveMapRenderer
{
    private const float NodeRadius = 15f;
    private static readonly Dictionary<string, Texture2D?> TextureCache = new(StringComparer.Ordinal);

    public static void RebuildLayout(InteractiveMapState state, Vector2 canvasSize)
    {
        state.NodePositions.Clear();
        state.PointLookup.Clear();

        ActMap? map = state.ActMap;
        if (map == null) return;

        var allPoints = map.GetAllMapPoints().ToList();

        if (map.StartingMapPoint != null && !allPoints.Any(p => p.coord.Equals(map.StartingMapPoint.coord)))
        {
            allPoints.Add(map.StartingMapPoint);
        }
        if (map.BossMapPoint != null && !allPoints.Any(p => p.coord.Equals(map.BossMapPoint.coord)))
        {
            allPoints.Add(map.BossMapPoint);
        }
        if (map.SecondBossMapPoint != null && !allPoints.Any(p => p.coord.Equals(map.SecondBossMapPoint.coord)))
        {
            allPoints.Add(map.SecondBossMapPoint);
        }

        if (allPoints.Count == 0) return;

        int minRow = allPoints.Min(p => p.coord.row);
        int maxRow = allPoints.Max(p => p.coord.row);
        int colCount = Math.Max(1, map.GetColumnCount());

        float width = Math.Max(360f, canvasSize.X);
        float height = Math.Max(520f, canvasSize.Y);

        float padX = 38f;
        float padTop = 38f;
        float padBottom = 34f;
        float usableW = width - padX * 2f;
        float usableH = height - padTop - padBottom;

        int rowSpan = Math.Max(1, maxRow - minRow);

        foreach (var pt in allPoints)
        {
            state.PointLookup[pt.coord] = pt;

            float normY = (float)(pt.coord.row - minRow) / rowSpan;
            float y = height - padBottom - normY * usableH;

            float x;
            if (pt.PointType == MapPointType.Boss || pt.PointType == MapPointType.Ancient)
            {
                x = width * 0.5f;
            }
            else
            {
                float normX = colCount > 1 ? (float)pt.coord.col / (colCount - 1) : 0.5f;
                x = padX + normX * usableW;
            }

            state.NodePositions[pt.coord] = new Vector2(x, y);
        }
    }

    public static void Draw(Control canvas, InteractiveMapState state)
    {
        RebuildLayout(state, canvas.Size);

        Font font = ThemeDB.FallbackFont;
        if (state.RunState == null || state.ActMap == null || state.NodePositions.Count == 0)
        {
            canvas.DrawString(
                font,
                new Vector2(20, Math.Max(100f, canvas.Size.Y * 0.5f)),
                "Run map will appear here",
                HorizontalAlignment.Left,
                -1,
                15,
                new Color(0.75f, 0.78f, 0.85f)
            );
            return;
        }

        // 1. 明るく見やすいゲーム内羊皮紙風マップ背景（テクスチャ破棄があっても絶対落ちないよう保護）
        try
        {
            DrawMapBackground(canvas, state.ActModel);
        }
        catch (Exception ex)
        {
            ModLogger.Warn($"[InteractiveMapRenderer] 背景描画フォールバック: {ex.Message}");
            canvas.DrawRect(new Rect2(Vector2.Zero, canvas.Size), new Color(0.93f, 0.89f, 0.79f, 0.98f), true);
        }

        var visitedSet = state.IsCurrentAct
            ? new HashSet<MapCoord>(state.RunState.VisitedMapCoords)
            : new HashSet<MapCoord>();
        var plannedSet = new HashSet<MapCoord>(state.SelectedRoute.Select(p => p.coord));

        Color baseEdgeColor = new Color(0.26f, 0.21f, 0.14f, 0.68f);
        Color visitedEdgeColor = new Color(0.10f, 0.62f, 0.30f, 0.95f);

        // 2. パス線（ゲーム内マップ風の点線・接続線）
        foreach (var pt in state.PointLookup.Values)
        {
            if (!state.NodePositions.TryGetValue(pt.coord, out Vector2 fromPos)) continue;

            foreach (var child in pt.Children)
            {
                if (!state.NodePositions.TryGetValue(child.coord, out Vector2 toPos)) continue;

                bool isVisitedEdge = visitedSet.Contains(pt.coord) && visitedSet.Contains(child.coord);
                if (isVisitedEdge)
                {
                    canvas.DrawLine(fromPos, toPos, visitedEdgeColor, 3.0f, true);
                }
                else
                {
                    DrawDottedLine(canvas, fromPos, toPos, baseEdgeColor, 2.2f, 5f, 4f);
                }
            }
        }

        // 3. 選択中ルートライン（イベントの黄色と被らない高コントラストのグレー）
        MapPoint? prevRoutePt = state.IsCurrentAct
            ? (state.RunState.CurrentMapPoint ?? state.ActMap.StartingMapPoint)
            : state.ActMap.StartingMapPoint;
        foreach (var routePt in state.SelectedRoute)
        {
            if (prevRoutePt != null &&
                state.NodePositions.TryGetValue(prevRoutePt.coord, out Vector2 p1) &&
                state.NodePositions.TryGetValue(routePt.coord, out Vector2 p2))
            {
                canvas.DrawLine(p1, p2, new Color(0.14f, 0.16f, 0.20f, 0.92f), 7.2f, true);
                canvas.DrawLine(p1, p2, new Color(0.70f, 0.74f, 0.80f, 0.98f), 4.2f, true);
            }
            prevRoutePt = routePt;
        }

        // 4. マップノード（種類別の強調カラーリング＋明るい背景円盤＋元の色彩を保ったゲーム内アイコン）
        foreach (var kvp in state.PointLookup)
        {
            MapCoord coord = kvp.Key;
            MapPoint pt = kvp.Value;
            Vector2 pos = state.NodePositions[coord];

            bool isCurrent = state.IsCurrentAct &&
                             state.RunState.CurrentMapCoord.HasValue &&
                             state.RunState.CurrentMapCoord.Value.Equals(coord);
            bool isVisited = visitedSet.Contains(coord);
            bool isPlanned = plannedSet.Contains(coord);

            bool isBoss = pt.PointType == MapPointType.Boss;
            bool isAncient = pt.PointType == MapPointType.Ancient;
            float iconSize = isBoss ? 40f : (isAncient ? 34f : 26f);
            float baseDiscRadius = iconSize * 0.56f;

            // 現在地・選択中ルートの外側ハロー
            if (isCurrent)
            {
                canvas.DrawCircle(pos, baseDiscRadius + 5.5f, new Color(0.05f, 0.92f, 1.0f, 0.98f));
            }
            else if (isPlanned)
            {
                canvas.DrawCircle(pos, baseDiscRadius + 4.8f, new Color(0.62f, 0.66f, 0.74f, 0.96f));
            }

            // マス種別ごとの強調カラーリング（通常敵=茶、焚火=赤、イベント=黄、エリート=紫、宝箱=青）
            Color accentColor = GetPointAccentColor(pt.PointType);
            if (isVisited && !isCurrent)
            {
                accentColor = accentColor.Darkened(0.25f);
            }
            canvas.DrawCircle(pos, baseDiscRadius + 2.6f, accentColor);

            // アイコンが映える明るいクリーム色円盤
            Color innerDiscColor = isVisited && !isCurrent
                ? new Color(0.84f, 0.82f, 0.76f, 0.95f)
                : new Color(0.98f, 0.96f, 0.90f, 0.98f);
            canvas.DrawCircle(pos, baseDiscRadius - 0.6f, innerDiscColor);

            (Texture2D? iconTex, Texture2D? outlineTex) = ResolvePointIconTextures(state, pt);
            bool drewIcon = false;
            if (iconTex != null && GodotObject.IsInstanceValid(iconTex))
            {
                try
                {
                    Rect2 rect = new Rect2(pos - new Vector2(iconSize * 0.5f, iconSize * 0.5f), new Vector2(iconSize, iconSize));
                    if (outlineTex != null && GodotObject.IsInstanceValid(outlineTex))
                    {
                        Color outlineTint = (isVisited && !isCurrent)
                            ? new Color(0.15f, 0.12f, 0.08f, 0.30f)
                            : new Color(0.12f, 0.09f, 0.06f, 0.55f);
                        canvas.DrawTextureRect(outlineTex, rect, false, outlineTint);
                    }

                    // RunHistory 用の 2D PNG アイコンを元の色彩のまま描画
                    Color iconTint = (isVisited && !isCurrent)
                        ? new Color(0.75f, 0.75f, 0.75f, 0.90f)
                        : Colors.White;
                    canvas.DrawTextureRect(iconTex, rect, false, iconTint);
                    drewIcon = true;
                }
                catch
                {
                    drewIcon = false;
                }
            }

            if (!drewIcon)
            {
                // テクスチャ未取得時のフォールバック表示（FallbackFontで確実に描画されるASCII文字を使用）
                canvas.DrawCircle(pos, baseDiscRadius - 1.2f, accentColor);
                string label = GetFallbackAsciiLabel(pt.PointType);
                int fontSize = isBoss ? 12 : 13;
                canvas.DrawString(
                    font,
                    pos + new Vector2(-baseDiscRadius, fontSize * 0.36f),
                    label,
                    HorizontalAlignment.Center,
                    baseDiscRadius * 2f,
                    fontSize,
                    Colors.White
                );
            }

            // 毛皮のコート（FurCoat）HP1 弱体化対象マーク（所持中＆エンシェント提示中いずれにも対応）
            if (state.FurCoatMarkedCoords.Contains(coord))
            {
                Color furRingColor = state.FurCoatIsPreview
                    ? new Color(0.95f, 0.36f, 0.96f, 0.92f)
                    : new Color(0.40f, 0.94f, 1.0f, 0.96f);
                canvas.DrawArc(pos, baseDiscRadius + 4.0f, 0f, Mathf.Tau, 24, furRingColor, 2.6f, true);

                Texture2D? furTex = UiFormatHelper.LoadRelicTextureSafe(ModelDb.Relic<FurCoat>());
                Vector2 badgeCenter = pos + new Vector2(baseDiscRadius * 0.78f, -baseDiscRadius * 0.78f);
                canvas.DrawCircle(badgeCenter, 9.5f, new Color(0.08f, 0.10f, 0.18f, 0.94f));
                canvas.DrawArc(badgeCenter, 9.5f, 0f, Mathf.Tau, 16, furRingColor, 1.6f, true);
                if (furTex != null && GodotObject.IsInstanceValid(furTex))
                {
                    Rect2 furRect = new Rect2(badgeCenter - new Vector2(7.5f, 7.5f), new Vector2(15f, 15f));
                    canvas.DrawTextureRect(furTex, furRect, false, Colors.White);
                }
                else
                {
                    canvas.DrawString(font, badgeCenter + new Vector2(-6f, 4f), "1", HorizontalAlignment.Center, 12f, 11, Colors.White);
                }
            }
        }
    }

    private static void DrawMapBackground(Control canvas, ActModel? actModel)
    {
        Rect2 fullRect = new Rect2(Vector2.Zero, canvas.Size);

        Color brightParchment = new Color(0.93f, 0.89f, 0.79f, 0.98f);
        if (actModel != null)
        {
            try
            {
                Color actBg = actModel.MapBgColor;
                if (actBg.A > 0.05f)
                {
                    brightParchment = actBg.Lerp(new Color(0.95f, 0.92f, 0.84f, 1.0f), 0.70f);
                }
            }
            catch { }
        }
        canvas.DrawRect(fullRect, brightParchment, true);

        if (actModel != null)
        {
            Texture2D? topTex = LoadTextureSafe(actModel.MapTopBgPath);
            Texture2D? midTex = LoadTextureSafe(actModel.MapMidBgPath);
            Texture2D? botTex = LoadTextureSafe(actModel.MapBotBgPath);

            if (midTex != null && GodotObject.IsInstanceValid(midTex))
            {
                float topH = (topTex != null && GodotObject.IsInstanceValid(topTex)) ? Math.Min(canvas.Size.Y * 0.14f, 84f) : 0f;
                float botH = (botTex != null && GodotObject.IsInstanceValid(botTex)) ? Math.Min(canvas.Size.Y * 0.14f, 84f) : 0f;
                float midH = Math.Max(0f, canvas.Size.Y - topH - botH);

                Color texTint = new Color(1.0f, 1.0f, 1.0f, 0.52f);
                if (topTex != null && GodotObject.IsInstanceValid(topTex) && topH > 0f)
                {
                    canvas.DrawTextureRect(topTex, new Rect2(0, 0, canvas.Size.X, topH), false, texTint);
                }
                if (midH > 0f)
                {
                    canvas.DrawTextureRect(midTex, new Rect2(0, topH, canvas.Size.X, midH), false, texTint);
                }
                if (botTex != null && GodotObject.IsInstanceValid(botTex) && botH > 0f)
                {
                    canvas.DrawTextureRect(botTex, new Rect2(0, topH + midH, canvas.Size.X, botH), false, texTint);
                }
            }
        }

        canvas.DrawRect(fullRect, new Color(0.45f, 0.36f, 0.22f, 0.85f), false, 2f);
    }

    private static Color GetPointAccentColor(MapPointType pointType)
    {
        return pointType switch
        {
            MapPointType.Monster => new Color(0.62f, 0.36f, 0.16f, 0.98f), // 通常敵: 茶色
            MapPointType.RestSite => new Color(0.92f, 0.22f, 0.18f, 0.98f), // 焚火: 赤
            MapPointType.Unknown => new Color(0.96f, 0.80f, 0.12f, 0.98f), // イベント: 黄色
            MapPointType.Elite => new Color(0.66f, 0.24f, 0.88f, 0.98f), // エリート: 紫
            MapPointType.Treasure => new Color(0.18f, 0.54f, 0.96f, 0.98f), // 宝箱: 青
            MapPointType.Shop => new Color(0.18f, 0.74f, 0.38f, 0.96f), // ショップ: 緑
            MapPointType.Ancient => new Color(0.76f, 0.50f, 0.94f, 0.98f), // 古の彫像: 紫金
            MapPointType.Boss => new Color(0.88f, 0.14f, 0.26f, 0.98f), // ボス: 深紅
            _ => new Color(0.45f, 0.45f, 0.50f, 0.95f)
        };
    }

    private static (Texture2D? Icon, Texture2D? Outline) ResolvePointIconTextures(InteractiveMapState state, MapPoint pt)
    {
        try
        {
            if (pt.PointType == MapPointType.Boss)
            {
                EncounterModel? boss = state.Boss;
                if (state.ActMap?.SecondBossMapPoint != null &&
                    pt.coord.Equals(state.ActMap.SecondBossMapPoint.coord) &&
                    state.SecondBoss != null)
                {
                    boss = state.SecondBoss;
                }

                if (boss != null)
                {
                    // NMapPointHistoryEntry と同じく、シェーダー不要な RunHistory 用 2D PNG を最優先で使用
                    Texture2D? histIcon = LoadTextureSafe(ImageHelper.GetRoomIconPath(MapPointType.Boss, RoomType.Boss, boss.Id));
                    Texture2D? histOutline = LoadTextureSafe(ImageHelper.GetRoomIconOutlinePath(MapPointType.Boss, RoomType.Boss, boss.Id));
                    if (histIcon != null) return (histIcon, histOutline);

                    if (!string.IsNullOrWhiteSpace(boss.BossNodePath))
                    {
                        Texture2D? bossNodeIcon = LoadTextureSafe(boss.BossNodePath + ".png");
                        Texture2D? bossNodeOutline = LoadTextureSafe(boss.BossNodePath + "_outline.png");
                        if (bossNodeIcon != null) return (bossNodeIcon, bossNodeOutline);
                    }
                }
                return (null, null);
            }

            if (pt.PointType == MapPointType.Ancient)
            {
                if (state.Ancient != null)
                {
                    // 1. RunHistory 用の 2D エンシェントアイコン（シェーダー不要・全エンシェントで存在保証）
                    Texture2D? histIcon = LoadTextureSafe(ImageHelper.GetRoomIconPath(MapPointType.Ancient, RoomType.Event, state.Ancient.Id));
                    Texture2D? histOutline = LoadTextureSafe(ImageHelper.GetRoomIconOutlinePath(MapPointType.Ancient, RoomType.Event, state.Ancient.Id));
                    if (histIcon != null) return (histIcon, histOutline);

                    // 2. マップノード用エンシェントアイコン
                    try
                    {
                        Texture2D? direct = state.Ancient.MapIcon;
                        if (direct != null && GodotObject.IsInstanceValid(direct)) return (direct, null);
                    }
                    catch { }

                    string entry = state.Ancient.Id.Entry.ToLowerInvariant();
                    Texture2D? packedIcon = LoadTextureSafe(ImageHelper.GetImagePath($"packed/map/ancients/ancient_node_{entry}.png"));
                    if (packedIcon != null) return (packedIcon, null);
                }
                return (null, null);
            }

            // 通常マス（通常敵・エリート・宝箱・ショップ・焚火・？）
            // NNormalMapPoint.IconPath の atlas スプライトは専用 ShaderMaterial (map_color) 前提で
            // シェーダー無しだと黒潰れ／黒丸になるため、シェーダー不要な RunHistory 用 2D PNG を使用する
            RoomType roomType = pt.PointType switch
            {
                MapPointType.Monster => RoomType.Monster,
                MapPointType.Elite => RoomType.Elite,
                MapPointType.Treasure => RoomType.Treasure,
                MapPointType.Shop => RoomType.Shop,
                MapPointType.RestSite => RoomType.RestSite,
                _ => RoomType.Event
            };
            Texture2D? normalHistIcon = LoadTextureSafe(ImageHelper.GetRoomIconPath(pt.PointType, roomType, null));
            Texture2D? normalHistOutline = LoadTextureSafe(ImageHelper.GetRoomIconOutlinePath(pt.PointType, roomType, null));
            if (normalHistIcon != null)
            {
                return (normalHistIcon, normalHistOutline);
            }
        }
        catch
        {
        }

        return (null, null);
    }

    private static Texture2D? LoadTextureSafe(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;

        if (TextureCache.TryGetValue(path, out Texture2D? cached))
        {
            if (cached != null && GodotObject.IsInstanceValid(cached))
            {
                return cached;
            }
            // AssetCache 等により破棄されていた場合はキャッシュから除去して再ロード
            TextureCache.Remove(path);
        }

        Texture2D? loaded = null;
        try
        {
            if (PreloadManager.Cache != null && PreloadManager.Cache.ContainsKey(path))
            {
                Texture2D? fromCache = PreloadManager.Cache.GetTexture2D(path);
                if (fromCache != null && GodotObject.IsInstanceValid(fromCache))
                {
                    loaded = fromCache;
                }
            }
        }
        catch { }

        if (loaded == null)
        {
            try
            {
                Texture2D? fromLoader = ResourceLoader.Load<Texture2D>(path);
                if (fromLoader != null && GodotObject.IsInstanceValid(fromLoader))
                {
                    loaded = fromLoader;
                }
            }
            catch
            {
                loaded = null;
            }
        }

        if (loaded != null)
        {
            TextureCache[path] = loaded;
        }
        return loaded;
    }

    private static void DrawDottedLine(Control canvas, Vector2 from, Vector2 to, Color color, float width, float dashLen, float gapLen)
    {
        Vector2 delta = to - from;
        float dist = delta.Length();
        if (dist <= 0.01f) return;

        Vector2 dir = delta / dist;
        float step = dashLen + gapLen;
        for (float t = 0f; t < dist; t += step)
        {
            float end = Math.Min(t + dashLen, dist);
            canvas.DrawLine(from + dir * t, from + dir * end, color, width, true);
        }
    }

    private static string GetFallbackAsciiLabel(MapPointType pointType)
    {
        return pointType switch
        {
            MapPointType.Monster => "M",
            MapPointType.Elite => "E",
            MapPointType.Boss => "BOSS",
            MapPointType.Treasure => "T",
            MapPointType.Shop => "$",
            MapPointType.RestSite => "R",
            MapPointType.Ancient => "ANC",
            MapPointType.Unknown => "?",
            _ => "."
        };
    }
}
