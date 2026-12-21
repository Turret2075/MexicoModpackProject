using System.Collections;
using Games.Reefscape.Enums;
using Games.Reefscape.GamePieceSystem;
using Games.Reefscape.Robots;
using MoSimCore.BaseClasses.GameManagement;
using MoSimCore.Enums;
using MoSimLib;
using RobotFramework.Components;
using RobotFramework.Controllers.GamePieceSystem;
using RobotFramework.Controllers.PidSystems;
using RobotFramework.Enums;
using RobotFramework.GamePieceSystem;
using UnityEngine;

/*
DEVOLT: elevador y pivot del elevador de Tecdroid, climber de un solo pivot de ROULT
(sin clickers), rodillos de alga (GenericRoller) y AnimationRollers del end effector.
Solo maneja una pieza de juego a la vez.
*/

namespace Prefabs.Reefscape.Robots.Mods.MexicoModpack.DevoltRobot
{
    public class DEVOLT : ReefscapeRobotBase
    {
        [Header("Elevator")]
        [SerializeField] private GenericElevator elevator;

        [Header("Pivot (en el elevador)")]
        [SerializeField] private GenericJoint pivotJoint;
        [SerializeField] private PidConstants pivotPid;
        [SerializeField] private float pivotStep;

        [Header("Climber (solo pivot)")]
        [SerializeField] private GenericJoint climberPivot;
        [SerializeField] private PidConstants climberPivotPid;
        [SerializeField] private JointAxis climberPivotAxis = JointAxis.Y;

        [Header("Rodillos de alga")]
        [SerializeField] private GenericRoller[] algaeRollers;
        [Tooltip("RPM al tumbar algas en LowAlgae, HighAlgae o Intake de alga. En Processor gira al reves.")]
        [SerializeField] private float algaeRollerRpm = 1000f;

        [Header("AnimationRollers (end effector)")]
        [SerializeField] private GenericAnimationJoint[] animationRollers;
        [SerializeField] private float animationRollerSpeed = 1000f;

        [Header("Robot Setpoints")]
        [SerializeField] private DEVOLTSetpoint stow;
        [SerializeField] private DEVOLTSetpoint intake;
        [SerializeField] private DEVOLTSetpoint groundAlgaeIntake;
        [SerializeField] private DEVOLTSetpoint l1;
        [SerializeField] private DEVOLTSetpoint l2;
        [SerializeField] private DEVOLTSetpoint l3;
        [SerializeField] private DEVOLTSetpoint l4;
        [SerializeField] private DEVOLTSetpoint l4Place;
        [SerializeField] private DEVOLTSetpoint lowAlgae;
        [SerializeField] private DEVOLTSetpoint highAlgae;
        [SerializeField] private DEVOLTSetpoint processor;
        [SerializeField] private DEVOLTSetpoint climb;
        [SerializeField] private DEVOLTSetpoint climbed;

        [Header("Game Piece Intakes")]
        [SerializeField] private ReefscapeGamePieceIntake coralIntake;
        [SerializeField] private ReefscapeGamePieceIntake algaeIntake;

        [Header("Game Piece States")]
        [SerializeField] private GamePieceState coralDefaultState;
        [SerializeField] private GamePieceState algaeStowState;

        [Header("Release Forces (Vector3)")]
        [SerializeField] private Vector3 algaeReleaseForce = new Vector3(0, 0, -1.2f);
        [SerializeField] private Vector3 coralL1ReleaseForce = new Vector3(0, 0, 3f);
        [SerializeField] private Vector3 coralL23ReleaseForce = new Vector3(0, 0, 6f);
        [SerializeField] private Vector3 coralL4ReleaseForce = new Vector3(0, 0, 5f);

        private RobotGamePieceController<ReefscapeGamePiece, ReefscapeGamePieceData>.GamePieceControllerNode _coralController;
        private RobotGamePieceController<ReefscapeGamePiece, ReefscapeGamePieceData>.GamePieceControllerNode _algaeController;

        private float _targetElevatorHeight;
        private float _targetPivotAngle;
        private float _targetClimberPivotAngle;
        private float _originalPivotMax;
        private bool _climbLocked;
        private bool _isPlacing;

        protected override void Start()
        {
            base.Start();

            pivotJoint.SetPid(pivotPid);
            climberPivot.SetPid(climberPivotPid);
            _originalPivotMax = pivotPid.Max;

            RobotGamePieceController.SetPreload(coralDefaultState);

            _coralController = RobotGamePieceController.GetPieceByName(ReefscapeGamePieceType.Coral.ToString());
            _algaeController = RobotGamePieceController.GetPieceByName(ReefscapeGamePieceType.Algae.ToString());

            _coralController.gamePieceStates = new[] { coralDefaultState };
            _coralController.intakes.Add(coralIntake);

            _algaeController.gamePieceStates = new[] { algaeStowState };
            _algaeController.intakes.Add(algaeIntake);

            SetSetpoint(stow);
        }

        private void LateUpdate()
        {
            pivotJoint.UpdatePid(pivotPid);
            climberPivot.UpdatePid(climberPivotPid);
        }

        private void FixedUpdate()
        {
            if (_coralController == null || _algaeController == null) return;
            if (BaseGameManager.Instance is null || BaseGameManager.Instance.RobotState == RobotState.Disabled) return;

            bool hasCoral = _coralController.HasPiece();
            bool hasAlgae = _algaeController.HasPiece();
            bool hasPiece = hasCoral || hasAlgae; // solo una pieza a la vez
            bool intakePressed = IntakeAction != null && IntakeAction.IsPressed();
            bool outtakePressed = OuttakeAction != null && OuttakeAction.IsPressed();

            _climbLocked = CurrentSetpoint is ReefscapeSetpoints.Climb or ReefscapeSetpoints.Climbed;
            DriveController.SetDriveMp(_climbLocked ? 0.5f : 1f);

            // Coral y alga siempre se guardan en su stow state.
            _coralController.SetTargetState(coralDefaultState);
            _algaeController.SetTargetState(algaeStowState);

            bool canIntake = intakePressed && !hasPiece && !_climbLocked;
            _coralController.RequestIntake(coralIntake, canIntake && IsCoralIntakeSetpoint());
            // El nodo de alga solo intakea en el intake de piso; en LowAlgae/HighAlgae solo giran los rodillos.
            _algaeController.RequestIntake(algaeIntake, canIntake && IsGroundAlgaeIntakeSetpoint());

            switch (CurrentSetpoint)
            {
                case ReefscapeSetpoints.Stow:
                    SetSetpoint(stow);
                    break;

                case ReefscapeSetpoints.Intake:
                    SetSetpoint(CurrentRobotMode == ReefscapeRobotMode.Coral ? intake : groundAlgaeIntake);
                    break;

                case ReefscapeSetpoints.L1:
                    SetSetpoint(l1);
                    break;

                case ReefscapeSetpoints.L2:
                    SetSetpoint(l2);
                    break;

                case ReefscapeSetpoints.L3:
                    SetSetpoint(l3);
                    break;

                case ReefscapeSetpoints.L4:
                    SetSetpoint(l4);
                    break;

                case ReefscapeSetpoints.Place:
                    SetSetpoint(PoseForPlace(LastSetpoint));
                    if (outtakePressed && hasPiece && !_isPlacing)
                        StartCoroutine(PlaceGamePiece(LastSetpoint, hasCoral));
                    break;

                case ReefscapeSetpoints.LowAlgae:
                    SetSetpoint(lowAlgae);
                    break;

                case ReefscapeSetpoints.HighAlgae:
                    SetSetpoint(highAlgae);
                    break;

                case ReefscapeSetpoints.Processor:
                    SetSetpoint(processor);
                    break;

                case ReefscapeSetpoints.Climb:
                    SetSetpoint(climb);
                    break;

                case ReefscapeSetpoints.Climbed:
                    SetSetpoint(climbed);
                    break;

                default:
                    // Setpoints que DEVOLT no tiene (Barge, Stack, RobotSpecial): regresa a Stow.
                    SetState(ReefscapeSetpoints.Stow);
                    break;
            }

            if (elevator != null) elevator.SetTarget(_targetElevatorHeight);
            pivotJoint.SetTargetAngle(_targetPivotAngle).withAxis(JointAxis.X).flipDirection();
            climberPivot.SetTargetAngle(_targetClimberPivotAngle).withAxis(climberPivotAxis);

            UpdatePivotSlew();
            UpdateRollers(intakePressed, outtakePressed, hasPiece, hasAlgae);
        }

        // Igual que Tecdroid: el pivot reduce su velocidad maxima mientras se mueve.
        private void UpdatePivotSlew()
        {
            float currentAngle = pivotJoint.GetSingleAxisAngle(JointAxis.X);

            if (Utils.WithinAngularRange(currentAngle, _targetPivotAngle, 15f))
                pivotPid.Max = Mathf.Max(pivotPid.Max - (pivotStep * Time.fixedDeltaTime), pivotStep);
            else
                pivotPid.Max = Mathf.Min(pivotPid.Max + (pivotStep * Time.fixedDeltaTime), _originalPivotMax);
        }

        private void UpdateRollers(bool intakePressed, bool outtakePressed, bool hasPiece, bool hasAlgae)
        {
            // Mientras se anota, la corrutina controla los AnimationRollers.
            if (_isPlacing) return;

            // Rodillos de alga: giran en LowAlgae, HighAlgae e Intake de alga.
            // En Processor giran al reves mientras se mantiene outtake.
            bool algaeRollersIntaking = intakePressed && !hasPiece && !_climbLocked && IsAlgaeRollerSetpoint();

            if (algaeRollersIntaking)
                foreach (var roller in algaeRollers) roller.OverrideRpm(algaeRollerRpm);
            else if (CurrentSetpoint == ReefscapeSetpoints.Processor && hasAlgae && outtakePressed)
                foreach (var roller in algaeRollers) roller.OverrideRpm(-algaeRollerRpm);
            else
                foreach (var roller in algaeRollers) roller.Stop();

            // AnimationRollers del end effector: giran al intakear coral.
            bool coralIntaking = intakePressed && !hasPiece && !_climbLocked && IsCoralIntakeSetpoint();

            if (coralIntaking)
                foreach (var wheel in animationRollers) wheel.VelocityRoller(animationRollerSpeed).useAxis(JointAxis.X);
            else
                foreach (var wheel in animationRollers) wheel.VelocityRoller(0).useAxis(JointAxis.X);
        }

        private IEnumerator PlaceGamePiece(ReefscapeSetpoints lastSetpoint, bool releasingCoral)
        {
            _isPlacing = true;

            if (releasingCoral)
            {
                foreach (var wheel in animationRollers) wheel.VelocityRoller(-animationRollerSpeed).useAxis(JointAxis.X);
                _coralController.ReleaseGamePieceWithForce(CoralReleaseForce(lastSetpoint));
            }
            else
            {
                // Outtake de alga: rodillos en reversa y nodo en outtake.
                foreach (var roller in algaeRollers) roller.OverrideRpm(-algaeRollerRpm);
                _algaeController.ReleaseGamePieceWithForce(algaeReleaseForce);
            }

            // Espera a que la pieza salga (estado en 0) o timeout de 0.5s.
            float timer = 0f;
            while ((_coralController.currentStateNum != 0 || _algaeController.currentStateNum != 0) && timer < 0.5f)
            {
                timer += Time.deltaTime;
                yield return null;
            }

            foreach (var wheel in animationRollers) wheel.VelocityRoller(0).useAxis(JointAxis.X);
            foreach (var roller in algaeRollers) roller.Stop();

            _isPlacing = false;
        }

        private Vector3 CoralReleaseForce(ReefscapeSetpoints lastSetpoint) => lastSetpoint switch
        {
            ReefscapeSetpoints.L1 => coralL1ReleaseForce,
            ReefscapeSetpoints.L4 => coralL4ReleaseForce,
            _ => coralL23ReleaseForce,
        };

        // Pose que se mantiene mientras se anota, segun de donde venia el robot.
        private DEVOLTSetpoint PoseForPlace(ReefscapeSetpoints lastSetpoint) => lastSetpoint switch
        {
            ReefscapeSetpoints.L4 => l4Place,
            ReefscapeSetpoints.L1 => l1,
            ReefscapeSetpoints.L2 => l2,
            ReefscapeSetpoints.L3 => l3,
            ReefscapeSetpoints.LowAlgae => lowAlgae,
            ReefscapeSetpoints.HighAlgae => highAlgae,
            ReefscapeSetpoints.Processor => processor,
            _ => stow,
        };

        private bool IsCoralIntakeSetpoint()
        {
            return CurrentSetpoint == ReefscapeSetpoints.Intake && CurrentRobotMode == ReefscapeRobotMode.Coral;
        }

        // Intake de piso de alga (GroundAlgaeIntake): rodillos y nodo.
        private bool IsGroundAlgaeIntakeSetpoint()
        {
            return CurrentSetpoint == ReefscapeSetpoints.Intake && CurrentRobotMode == ReefscapeRobotMode.Algae;
        }

        // Rodillos de alga: LowAlgae y HighAlgae (solo rodillos) y el intake de piso.
        private bool IsAlgaeRollerSetpoint()
        {
            return CurrentSetpoint is ReefscapeSetpoints.LowAlgae or ReefscapeSetpoints.HighAlgae || IsGroundAlgaeIntakeSetpoint();
        }

        private void SetSetpoint(DEVOLTSetpoint setpoint)
        {
            if (setpoint == null) return;
            _targetElevatorHeight = setpoint.elevatorHeight;
            _targetPivotAngle = setpoint.pivotAngle;
            _targetClimberPivotAngle = setpoint.climberPivotAngle;
        }
    }
}
