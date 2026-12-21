using UnityEngine;

namespace Prefabs.Reefscape.Robots.Mods.MexicoModpack.DevoltRobot
{
    [CreateAssetMenu(fileName = "Setpoint", menuName = "Robot/DEVOLT Setpoint", order = 0)]
    public class DEVOLTSetpoint : ScriptableObject
    {
        [Tooltip("Inches. Altura del elevador.")] public float elevatorHeight;
        [Tooltip("Degrees. Pivot en el elevador.")] public float pivotAngle;
        [Tooltip("Degrees. Pivot del climber.")] public float climberPivotAngle;
    }
}
