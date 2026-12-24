namespace TerrariaWorldSwitcher;

//Used to be called AppContext, renamed because it clashed with System.AppContext.
//It no longer prints by itself: whoever cares (the CLI) subscribes to Changed.
public static class AppStateTracker
{
    public static AppState State { get; private set; } = AppState.Idle;

    public static event Action<AppState>? Changed;

    public static void SetState(AppState state)
    {
        State = state;
        Changed?.Invoke(state);
    }
}
