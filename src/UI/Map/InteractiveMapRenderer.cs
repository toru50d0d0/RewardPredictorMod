using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using MegaCrit.Sts2.Core.Map;

namespace RewardPredictorMod;

public static class InteractiveMapRenderer
{
    private const float NodeRadius = 15f;

    public static void RebuildLayout(InteractiveMapState state, Vector2 canvasSize)
    {
        state.NodePositions.Clear();
        state.PointLookup.Clear();

        if (state.RunState?.Map == null) return;

        ActMap map = state.RunState.Map;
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

        float width = Math.Max(340f, canvasSize.X);
        float height = Math.Max(540f, canvasSize.Y);

        float padX = 34f;
        float padY = 28f;
        float usableW = width - padX * 2f;
        float usableH = height - padY * 2f;

        int rowSpan = Math.Max(1, maxRow - minRow);

        foreach (var pt in allPoints)
        {
            state.PointLookup[pt.coord] = pt;

            float normY = (float)(pt.coord.row - minRow) / rowSpan;
            float y = height - padY - normY * usableH;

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
        if (state.RunState?.Map == null || state.NodePositions.Count == 0)
        {
            canvas.DrawString(
                font,
                new Vector2(20, Math.Max(100f, canvas.Size.Y * 0.5f)),
                "ラン開始後にActマップが表示されます",
                HorizontalAlignment.Left,
                -1,
                15,
                new Color(0.75f, 0.78f, 0.85f)
            );
            return;
        }

        var visitedSet = new HashSet<MapCoord>(state.RunState.VisitedMapCoords);
        var plannedSet = new HashSet<MapCoord>(state.SelectedRoute.Select(p => p.coord));

        foreach (var pt in state.PointLookup.Values)
        {
            if (!state.NodePositions.TryGetValue(pt.coord, out Vector2 fromPos)) continue;

            foreach (var child in pt.Children)
            {
                if (!state.NodePositions.TryGetValue(child.coord, out Vector2 toPos)) continue;

                bool isVisitedEdge = visitedSet.Contains(pt.coord) && visitedSet.Contains(child.coord);
                Color lineColor = isVisitedEdge
                    ? new Color(0.30f, 0.82f, 0.48f, 0.85f)
                    : new Color(0.42f, 0.46f, 0.55f, 0.45f);

                canvas.DrawLine(fromPos, toPos, lineColor, isVisitedEdge ? 2.5f : 1.5f, true);
            }
        }

        MapPoint? prevRoutePt = state.RunState.CurrentMapPoint ?? state.RunState.Map.StartingMapPoint;
        foreach (var routePt in state.SelectedRoute)
        {
            if (prevRoutePt != null &&
                state.NodePositions.TryGetValue(prevRoutePt.coord, out Vector2 p1) &&
                state.NodePositions.TryGetValue(routePt.coord, out Vector2 p2))
            {
                canvas.DrawLine(p1, p2, new Color(1.0f, 0.84f, 0.20f, 0.95f), 4.5f, true);
            }
            prevRoutePt = routePt;
        }

        foreach (var kvp in state.PointLookup)
        {
            MapCoord coord = kvp.Key;
            MapPoint pt = kvp.Value;
            Vector2 pos = state.NodePositions[coord];

            bool isCurrent = state.RunState.CurrentMapCoord.HasValue && state.RunState.CurrentMapCoord.Value.Equals(coord);
            bool isVisited = visitedSet.Contains(coord);
            bool isPlanned = plannedSet.Contains(coord);

            Color bgColor = GetNodeColor(pt.PointType.ToString());
            if (isVisited && !isCurrent)
            {
                bgColor = bgColor.Darkened(0.4f);
            }

            if (isCurrent)
            {
                canvas.DrawCircle(pos, NodeRadius + 6f, new Color(0.10f, 0.92f, 1.0f, 0.95f));
            }
            else if (isPlanned)
            {
                canvas.DrawCircle(pos, NodeRadius + 5f, new Color(1.0f, 0.84f, 0.15f, 0.95f));
            }
            else if (isVisited)
            {
                canvas.DrawCircle(pos, NodeRadius + 2.5f, new Color(0.25f, 0.80f, 0.40f, 0.85f));
            }

            canvas.DrawCircle(pos, NodeRadius, bgColor);
            canvas.DrawCircle(pos, NodeRadius * 0.75f, bgColor.Lightened(0.15f));

            string label = GetShortLabel(pt.PointType.ToString());
            canvas.DrawString(
                font,
                pos + new Vector2(-NodeRadius, 5f),
                label,
                HorizontalAlignment.Center,
                NodeRadius * 2f,
                13,
                new Color(1f, 1f, 1f, 0.95f)
            );
        }
    }

    private static Color GetNodeColor(string typeName)
    {
        return typeName switch
        {
            "Monster" => new Color(0.22f, 0.27f, 0.36f),
            "Elite" => new Color(0.55f, 0.22f, 0.65f),
            "Boss" => new Color(0.90f, 0.12f, 0.32f),
            "Treasure" => new Color(0.20f, 0.45f, 0.85f),
            "Shop" or "Merchant" => new Color(0.18f, 0.65f, 0.30f),
            "RestSite" or "Rest" => new Color(0.85f, 0.25f, 0.18f),
            "Ancient" => new Color(0.52f, 0.30f, 0.78f),
            "Unknown" or "Event" => new Color(0.85f, 0.72f, 0.18f),
            _ => new Color(0.20f, 0.20f, 0.25f)
        };
    }

    private static string GetShortLabel(string typeName)
    {
        return typeName switch
        {
            "Monster" => "戦",
            "Elite" => "鬼",
            "Boss" => "王",
            "Treasure" => "宝",
            "Shop" or "Merchant" => "店",
            "RestSite" or "Rest" => "炎",
            "Ancient" => "古",
            "Unknown" or "Event" => "？",
            _ => "・"
        };
    }
}