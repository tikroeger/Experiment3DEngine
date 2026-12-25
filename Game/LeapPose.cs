using System;
using System.Collections.Generic;
using Godot;
using Sim;

/// <summary>
/// Makes a leap (<see cref="Agent.InLeap"/>) look like one: the figure leans into it, stretches at the top and comes down
/// leaning back. The bow through the air is in the position of the agent already. It bends the <see cref="AgentView"/>s from outside, which
/// knows nothing of it: <c>AddChild(LeapPose.Create(() =&gt; people))</c>.
/// </summary>
public sealed partial class LeapPose : Node
{
    private Func<IEnumerable<AgentView>> _people = null!;
    private readonly HashSet<AgentView> _bent = new();

    public static LeapPose Create(Func<IEnumerable<AgentView>> people) =>
        new() { Name = "LeapPose", _people = people, ProcessPriority = 1 }; // after the figures, before what they hold

    public override void _Process(double delta)
    {
        foreach (var view in _people())
        {
            if (view.Agent.InLeap is not { } leap)
            {
                if (_bent.Remove(view)) view.Scale = Vector3.One; // (the turn it gives itself in every frame)
                continue;
            }
            _bent.Add(view);
            float t = (float)leap.Progress;
            float lean = 0.42f * Mathf.Cos(Mathf.Pi * t) * Mathf.SmoothStep(0, 0.15f, t) * Mathf.SmoothStep(1, 0.9f, t), up = Mathf.Sin(Mathf.Pi * t);
            view.Rotation = new Vector3(lean, view.Rotation.Y, 0);
            view.Scale = new Vector3(1 - 0.05f * up, 1 + 0.07f * up, 1 - 0.05f * up);
        }
        _bent.RemoveWhere(v => !IsInstanceValid(v));
    }
}
