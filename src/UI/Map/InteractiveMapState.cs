using System.Collections.Generic;
using Godot;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Runs;

namespace RewardPredictorMod;

public class InteractiveMapState
{
    public IRunState? RunState { get; set; }
    public Dictionary<MapCoord, Vector2> NodePositions { get; } = new Dictionary<MapCoord, Vector2>();
    public Dictionary<MapCoord, MapPoint> PointLookup { get; } = new Dictionary<MapCoord, MapPoint>();
    public List<MapPoint> SelectedRoute { get; } = new List<MapPoint>();
    public bool IsRightDragging { get; set; }

    public void Reset()
    {
        RunState = null;
        SelectedRoute.Clear();
        NodePositions.Clear();
        PointLookup.Clear();
        IsRightDragging = false;
    }
}