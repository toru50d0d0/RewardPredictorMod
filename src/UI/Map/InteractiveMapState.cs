using System.Collections.Generic;
using Godot;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;

namespace RewardPredictorMod;

public class InteractiveMapState
{
    public IRunState? RunState { get; set; }
    public int TargetActIndex { get; set; }
    public ActModel? ActModel { get; set; }
    public ActMap? ActMap { get; set; }
    public bool IsCurrentAct { get; set; }
    public bool IsPastAct { get; set; }
    public AncientEventModel? Ancient { get; set; }
    public EncounterModel? Boss { get; set; }
    public EncounterModel? SecondBoss { get; set; }

    public Dictionary<MapCoord, Vector2> NodePositions { get; } = new Dictionary<MapCoord, Vector2>();
    public Dictionary<MapCoord, MapPoint> PointLookup { get; } = new Dictionary<MapCoord, MapPoint>();
    public List<MapPoint> SelectedRoute { get; } = new List<MapPoint>();
    public HashSet<MapCoord> FurCoatMarkedCoords { get; } = new HashSet<MapCoord>();
    public bool FurCoatIsPreview { get; set; }
    public bool IsRightDragging { get; set; }

    public void Reset()
    {
        RunState = null;
        TargetActIndex = 0;
        ActModel = null;
        ActMap = null;
        IsCurrentAct = false;
        IsPastAct = false;
        Ancient = null;
        Boss = null;
        SecondBoss = null;
        SelectedRoute.Clear();
        FurCoatMarkedCoords.Clear();
        FurCoatIsPreview = false;
        NodePositions.Clear();
        PointLookup.Clear();
        IsRightDragging = false;
    }
}
