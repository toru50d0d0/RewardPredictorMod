using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using MegaCrit.Sts2.Core.Map;

namespace RewardPredictorMod;

public static class InteractiveMapInputHandler
{
    public static void HandleGuiInput(InputEvent @event, InteractiveMapState state, Action onRouteChanged)
    {
        if (state.RunState == null || state.ActMap == null) return;
        if (state.IsPastAct) return;

        if (@event is InputEventMouseButton mb && mb.ButtonIndex == MouseButton.Right)
        {
            if (mb.Pressed)
            {
                state.IsRightDragging = true;
                TrySelectNodeAt(mb.Position, isInitialClick: true, state, onRouteChanged);
            }
            else
            {
                state.IsRightDragging = false;
            }
        }
        else if (@event is InputEventMouseMotion mm && state.IsRightDragging)
        {
            TrySelectNodeAt(mm.Position, isInitialClick: false, state, onRouteChanged);
        }
    }

    private static void TrySelectNodeAt(Vector2 mousePos, bool isInitialClick, InteractiveMapState state, Action onRouteChanged)
    {
        if (state.RunState == null || state.ActMap == null) return;

        MapPoint? hitPoint = FindNearestNode(mousePos, 28f, state);
        if (hitPoint == null) return;

        int existingIdx = state.SelectedRoute.FindIndex(p => p.coord.Equals(hitPoint.coord));
        if (existingIdx >= 0)
        {
            if (isInitialClick)
            {
                state.SelectedRoute.RemoveRange(existingIdx + 1, state.SelectedRoute.Count - (existingIdx + 1));
                PredictionManager.SetPlannedRouteForAct(state.TargetActIndex, state.SelectedRoute);
                onRouteChanged();
            }
            return;
        }

        MapPoint? currentLoc = state.IsCurrentAct ? state.RunState.CurrentMapPoint : null;
        MapPoint? origin = currentLoc ?? state.ActMap.StartingMapPoint;
        MapPoint? lastPoint = state.SelectedRoute.LastOrDefault() ?? origin;

        if (lastPoint == null)
        {
            state.SelectedRoute.Add(hitPoint);
            PredictionManager.SetPlannedRouteForAct(state.TargetActIndex, state.SelectedRoute);
            onRouteChanged();
            return;
        }

        if (origin != null && origin.coord.Equals(lastPoint.coord) && !lastPoint.Children.Any(c => c.coord.Equals(hitPoint.coord)))
        {
            var autoPath = lastPoint.BFS_FindPath(hitPoint).ToList();
            if (autoPath.Count > 1)
            {
                foreach (var step in autoPath.Skip(1))
                {
                    if (!state.SelectedRoute.Any(p => p.coord.Equals(step.coord)))
                    {
                        state.SelectedRoute.Add(step);
                    }
                }
                PredictionManager.SetPlannedRouteForAct(state.TargetActIndex, state.SelectedRoute);
                onRouteChanged();
                return;
            }
        }

        if (lastPoint.Children.Any(c => c.coord.Equals(hitPoint.coord)))
        {
            state.SelectedRoute.Add(hitPoint);
            PredictionManager.SetPlannedRouteForAct(state.TargetActIndex, state.SelectedRoute);
            onRouteChanged();
            return;
        }

        var path = lastPoint.BFS_FindPath(hitPoint).ToList();
        if (path.Count > 1)
        {
            foreach (var step in path.Skip(1))
            {
                if (!state.SelectedRoute.Any(p => p.coord.Equals(step.coord)))
                {
                    state.SelectedRoute.Add(step);
                }
            }
            PredictionManager.SetPlannedRouteForAct(state.TargetActIndex, state.SelectedRoute);
            onRouteChanged();
        }
        else if (isInitialClick)
        {
            state.SelectedRoute.Clear();
            var fromStart = origin?.BFS_FindPath(hitPoint).ToList();
            if (fromStart != null && fromStart.Count > 1)
            {
                state.SelectedRoute.AddRange(fromStart.Skip(1));
            }
            else
            {
                state.SelectedRoute.Add(hitPoint);
            }
            PredictionManager.SetPlannedRouteForAct(state.TargetActIndex, state.SelectedRoute);
            onRouteChanged();
        }
    }

    private static MapPoint? FindNearestNode(Vector2 pos, float maxDist, InteractiveMapState state)
    {
        MapPoint? best = null;
        float bestDist = maxDist;

        foreach (var kvp in state.NodePositions)
        {
            float d = kvp.Value.DistanceTo(pos);
            if (d <= bestDist && state.PointLookup.TryGetValue(kvp.Key, out var pt))
            {
                bestDist = d;
                best = pt;
            }
        }
        return best;
    }
}
