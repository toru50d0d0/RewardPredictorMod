using Godot;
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
            CustomMinimumSize = new Vector2(360, 560),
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

    public void SetRunState(IRunState? runState)
    {
        _state.RunState = runState;
        _state.SelectedRoute.Clear();
        _state.SelectedRoute.AddRange(PredictionManager.PlannedRoute);
        Canvas.QueueRedraw();
    }

    public void ClearRoute()
    {
        _state.SelectedRoute.Clear();
        PredictionManager.SetPlannedRoute(_state.SelectedRoute);
        Canvas.QueueRedraw();
    }
}