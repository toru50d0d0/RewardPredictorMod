using Godot;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;

namespace RewardPredictorMod;

public class InteractiveMapController
{
    public Control Canvas { get; }

    private readonly InteractiveMapState _state = new InteractiveMapState();

    public InteractiveMapController()
    {
        Canvas = new Control
        {
            Name = "InteractiveMapCanvas",
            MouseFilter = Control.MouseFilterEnum.Stop,
            ClipContents = true,
            CustomMinimumSize = new Vector2(360, 520),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };

        Canvas.Draw += () => InteractiveMapRenderer.Draw(Canvas, _state);
        Canvas.GuiInput += (eventArg) => InteractiveMapInputHandler.HandleGuiInput(eventArg, _state, () => Canvas.QueueRedraw());
        Canvas.Resized += () => Canvas.QueueRedraw();
    }

    public void Reset()
    {
        _state.Reset();
        Canvas.QueueRedraw();
    }

    public void SetRunState(IRunState? runState, int targetActIndex)
    {
        _state.RunState = runState;
        _state.TargetActIndex = targetActIndex;

        if (runState == null)
        {
            _state.ActModel = null;
            _state.ActMap = null;
            _state.IsCurrentAct = false;
            _state.IsPastAct = false;
            _state.Ancient = null;
            _state.Boss = null;
            _state.SecondBoss = null;
            _state.SelectedRoute.Clear();
            Canvas.QueueRedraw();
            return;
        }

        ActModel? actModel = ActForecastService.GetActModel(runState, targetActIndex);
        _state.ActModel = actModel;
        _state.ActMap = ActForecastService.GetOrCreateMapForAct(runState, targetActIndex);
        _state.IsCurrentAct = (targetActIndex == runState.CurrentActIndex);
        _state.IsPastAct = (targetActIndex < runState.CurrentActIndex);

        AncientEventModel? ancient = null;
        EncounterModel? boss = null;
        EncounterModel? secondBoss = null;
        if (actModel != null)
        {
            try { ancient = actModel.Ancient; } catch { }
            try { boss = actModel.BossEncounter; } catch { }
            try { if (actModel.HasSecondBoss) secondBoss = actModel.SecondBossEncounter; } catch { }
        }
        _state.Ancient = ancient;
        _state.Boss = boss;
        _state.SecondBoss = secondBoss;

        _state.SelectedRoute.Clear();
        _state.SelectedRoute.AddRange(PredictionManager.GetPlannedRouteForAct(targetActIndex));

        _state.FurCoatMarkedCoords.Clear();
        var (furCoords, isPreview) = OutOfCombatForeseer.GetFurCoatMarkedCoordsForAct(runState, _state.ActMap, targetActIndex);
        foreach (var c in furCoords) _state.FurCoatMarkedCoords.Add(c);
        _state.FurCoatIsPreview = isPreview;

        Canvas.QueueRedraw();
    }

    public void ClearRoute()
    {
        _state.SelectedRoute.Clear();
        PredictionManager.SetPlannedRouteForAct(_state.TargetActIndex, _state.SelectedRoute);
        Canvas.QueueRedraw();
    }
}
