using Keen.Game2.Client.WorldObjects.Character;
using Keen.VRage.Library.Definitions;
using Keen.VRage.Core.Input;
using Keen.VRage.Input;
using Keen.VRage.Input.EngineComponents;
using Keen.VRage.Library.Mathematics;
using SE2Core;

namespace SE2VkbHosas.Game;

/// <summary>Routes profile GUIDs through the game's simulated-input path and active contexts.</summary>
internal sealed class NativeActions
{
    private readonly Dictionary<InputActionDefinition, float> active = new();
    private readonly HashSet<Guid> reported = new();
    private ActionInputProcessorBaseComponent? previous;
    private bool ready;

    public void Update(IInputProcessor? processor, HosasSettings settings, IEnumerable<VkbDevices.Device> devices,
        bool focused, IReadOnlySet<string> buttonActions, HatOrbit.Frame? orbit, bool allowCharacterBoost,string? panel=null)
    {
        if (processor is not ActionInputProcessorBaseComponent input
            || (input.InputMode & IInputProcessor.InputModeEnum.Simulated) == 0)
        {
            HatOrbit.SetModifierRequested(false);
            return;
        }
        if (!ReferenceEquals(input,previous))
        {
            active.Clear();
            ready = false;
            previous = input;
        }

        var requested = new Dictionary<Guid,float>();
        if (focused)
        {
            foreach (var (name,binding) in settings.Axes)
                if (Id(name,out var id) && !settings.Gestures.IsOrbitAxis(binding.Device,binding.Axis) && binding.Read(settings.FindDevice(binding.Device,devices)?.State) is var value && value != 0)
                    Record(id,value);
            NativeButton.Collect(buttonActions, Record);
            if (allowCharacterBoost && buttonActions.Contains("Boost"))
                foreach (var definition in DefinitionManager.Instance.GetDefinitionsOfType<CharacterMovementInputHandlerDefinition>())
                    if (definition.BoostMode is { } boost && input.Mapping.ContainsAction(boost))
                        Record(boost.Guid,1);
        }

        if (orbit != null)
        {
            Record(orbit.Modifier,1);
            if (orbit.Pointer is { } pointer) Record(pointer,1);
            if (orbit.Zoom is { } zoom) Record(zoom,orbit.ZoomAmount);
        }
        if (!focused) ready = false;
        else if (requested.Count == 0) ready = true;
        var desired = new Dictionary<InputActionDefinition,float>();
        if (!ready) requested.Clear();
        if (panel!=null && NativeButton.Parse(panel,out var panelId,out float panelAmount) && (!focused || !ready))
            Record(panelId,panelAmount);
        if (!ready && orbit!=null && panel is "ThirdPersonZoomIn" or "ThirdPersonZoomOut")
        {
            Record(orbit.Modifier,1);
            if (orbit.Zoom is { } panelZoom) Record(panelZoom,orbit.ZoomAmount);
        }
        if (requested.Count != 0)
        {
            foreach (var pair in input.Mapping)
                if (requested.TryGetValue(pair.Value.Guid,out var amount)
                    && (pair.Value.ExpectedInputType != InputType.Digital || Math.Abs(amount) >= .5f))
                    desired.TryAdd(pair.Value,amount);
            foreach (var missing in requested.Keys.Except(input.Mapping.Select(pair=>pair.Value.Guid)))
                if (reported.Add(missing)) Log.Write($"SE2 action {missing} has no control mapping in the game.");
        }

        HatOrbit.SetModifierRequested(orbit != null && desired.Keys.Any(action => action.Guid == orbit.Modifier));
        foreach (var action in active.Keys.Except(desired.Keys).ToArray())
        {
            if (input.Mapping.ContainsAction(action)) input.Release(action);
            active.Remove(action);
        }

        foreach (var (action,amount) in desired)
        {
            if (action.ExpectedInputType != InputType.Pointer && active.TryGetValue(action,out var last)
                && Math.Abs(last-amount) < .002f) continue;
            if (!input.Mapping.TryGetActionControls(action,out var controls) || controls.Count == 0) continue;
            var type = Nullable.GetUnderlyingType(controls[0].GetType().GetProperty("ValueOverride")?.PropertyType ?? typeof(object));
            if (type == typeof(bool)) input.Hold(action,true);
            else if (type == typeof(float)) input.Hold(action,amount);
            else if (type == typeof(Vector2)) input.Hold(action,orbit?.Pointer==action.Guid?orbit.Delta:new Vector2(amount,0));
            else
            {
                if (reported.Add(action.Guid)) Log.Write($"SE2 action {action.Name} uses an unsupported control type.");
                continue;
            }
            active[action] = amount;
        }

        void Record(Guid id,float amount)
        {
            if (!requested.TryGetValue(id,out var existing) || Math.Abs(amount)>Math.Abs(existing)) requested[id]=amount;
        }
    }

    private static bool Id(string name,out Guid id)
    {
        id = default;
        return name.StartsWith("game:",StringComparison.Ordinal) && Guid.TryParse(name.AsSpan(5),out id);
    }
}



