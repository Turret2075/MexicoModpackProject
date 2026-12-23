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

        [Header("Rodillos de alga (GenericRoller)")]
        [Tooltip("RPM de los rodillos de alga. Mismo valor en todos; el sentido sale del flip del prefab.")]
        [SerializeField] private float algaeRollerRpm = 1000f;
        [SerializeField] private GenericRoller[] algaeRollers;

        [Header("AnimationRollers (end effector)")]
        [Tooltip("Velocidad de los AnimationRollers. Mismo valor en todos; el sentido sale del flip del prefab.")]
        [SerializeField] private float animationRollerSpeed = 1000f;
        [SerializeField] private GenericAnimationJoint[] animationRollers;

        [Header("Tiempos de intake")]
        [Tooltip("Inches. Tolerancia para dar por llegado el elevador antes de activar el intake de alga.")]
        [SerializeField] private float elevatorTolerance = 0.5f;
        [Tooltip("Degrees. Tolerancia para dar por llegado el brazo.")]
        [SerializeField] private float armTolerance = 3f;

        [Header("Audio")]
        [SerializeField] private AudioSource rollerSource;
        [SerializeField] private AudioClip rollerClip;
        [SerializeField] private AudioSource algaeStallSource;
        [SerializeField] private AudioClip algaeStallClip;

        [Header("Outtake")]
        [Tooltip("Segundos minimos que los rodillos y el audio corren al anotar, aunque la pieza salga al instante.")]
        [SerializeField] private float outtakeMinTime = 0.4f;

        [Header("Animation rollers")]
        [Tooltip("Eje de giro de los AnimationRollers (X o Y segun el prefab).")]
        [SerializeField] private JointAxis animationRollerAxis = JointAxis.X;

        [Header("Algae outtake")]
        [Tooltip("Inches. Cuanto sube el elevador desde el setpoint de donde se anota el alga. Se mantiene hasta cambiar de setpoint.")]
        [SerializeField] private float algaeOuttakeElevatorRise = 3f;
        [Tooltip("Degrees. Cuanto mueve el pivot al anotar alga, sobre el setpoint de donde se anota. Se mantiene hasta cambiar de setpoint.")]
        [SerializeField] private float algaeOuttakePivotOffset = 0f;
        private float _elevatorRise;
        private float _pivotOffset;

        [Header("Center of Mass")]
        [SerializeField] private float climbedCenterOfMassX;
        [SerializeField] private float climbedCenterOfMassZ;

        [Header("Coral station drop")]
        [Tooltip("Metros de DropDistance cuando el robot esta listo para recibir coral en Intake de coral.")]
        [SerializeField] private float coralDropDistance = 1.5f;
        [Tooltip("Segundos en Intake de coral antes de subir DropDistance a coralDropDistance. Fuera de Intake de coral DropDistance es 0.")]
        [SerializeField] private float coralDropDelay = 0.5f;

        [Header("Robot Setpoints")]
        [SerializeField] private DEVOLTSetpoint stow;
        [SerializeField] private DEVOLTSetpoint algaeStow;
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
        private float _coralDropTimer;
        private Rigidbody _mainRb;
        private Vector3 _originalCenterOfMass;
        private bool _isCgShifted;
        private bool _climbLocked;
        private bool _isPlacing;
        private DEVOLTSetpoint _currentPose;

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

            // Los rodillos de alga solo colisionan con alga: todo lo demas queda excluido en sus colliders.
            LayerMask algaeMask = LayerMask.GetMask("Algae");
            if (algaeMask.value != 0)
            {
                foreach (var roller in algaeRollers)
                {
                    if (roller == null) continue;
                    foreach (var col in roller.GetComponentsInChildren<Collider>())
                    {
                        col.includeLayers = algaeMask.value;
                        col.excludeLayers = ~algaeMask.value;
                    }
                }
            }

            if (rollerSource != null)
            {
                rollerSource.clip = rollerClip;
                rollerSource.loop = true;
                rollerSource.Stop();
            }
            if (algaeStallSource != null)
            {
                algaeStallSource.clip = algaeStallClip;
                algaeStallSource.loop = true;
                algaeStallSource.Stop();
            }

            _mainRb = GetComponent<Rigidbody>();
            if (_mainRb != null) _originalCenterOfMass = _mainRb.centerOfMass;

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
            if (BaseGameManager.Instance is null || BaseGameManager.Instance.RobotState == RobotState.Disabled)
            {
                StopAllRollers();
                return;
            }

            bool hasCoral = _coralController.HasPiece();
            bool hasAlgae = _algaeController.HasPiece();
            bool hasPiece = hasCoral || hasAlgae; // solo una pieza a la vez
            bool intakePressed = IntakeAction != null && IntakeAction.IsPressed();
            bool outtakePressed = OuttakeAction != null && OuttakeAction.IsPressed();


            _climbLocked = CurrentSetpoint is ReefscapeSetpoints.Climb or ReefscapeSetpoints.Climbed;
            DriveController.SetDriveMp(_climbLocked ? 0.5f : 1f);

            // Coral y alga siempre se guardan en su stow state.
            _coralController.SetTargetState(coralDefaultState);
            // Mueve el intake de coral a su target para que RequestIntake pueda pedir la pieza (como Tecdroid).
            _coralController.MoveIntake(coralIntake, coralDefaultState.stateTarget);
            _algaeController.SetTargetState(algaeStowState);

            if (CurrentSetpoint != ReefscapeSetpoints.Place)
            {
                _elevatorRise = 0f;
                _pivotOffset = 0f;
            }

            switch (CurrentSetpoint)
            {
                case ReefscapeSetpoints.Stow:
                    // Con alga en el robot el brazo se queda en la pose de AlgaeStow.
                    SetSetpoint(hasAlgae ? algaeStow : stow);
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

            if (elevator != null) elevator.SetTarget(_targetElevatorHeight + _elevatorRise);
            pivotJoint.SetTargetAngle(_targetPivotAngle + _pivotOffset).withAxis(JointAxis.X).flipDirection();
            climberPivot.SetTargetAngle(_targetClimberPivotAngle).withAxis(climberPivotAxis);

            // Pedidos de intake despues de aplicar los targets de este frame.
            // Alga de piso: solo cuando brazo y elevador ya estan en la pose de groundAlgaeIntake.
            bool canIntake = intakePressed && !hasPiece && !_climbLocked;
            _coralController.RequestIntake(coralIntake, canIntake && IsCoralIntakeSetpoint());
            _algaeController.RequestIntake(algaeIntake, canIntake && IsGroundAlgaeIntakeSetpoint() && ArmAndElevatorReached(groundAlgaeIntake));

            // Drop distance de la coral station: 0 fuera de Intake de coral; coralDropDistance despues de coralDropDelay.
            bool wantsCoral = IsCoralIntakeSetpoint() && !hasPiece && !_climbLocked;
            _coralDropTimer = wantsCoral ? _coralDropTimer + Time.fixedDeltaTime : 0f;
            if (CurrentCoralStationMode != null)
            {
                CurrentCoralStationMode.DropDistance = wantsCoral && _coralDropTimer >= coralDropDelay ? coralDropDistance : 0f;
            }

            UpdatePivotSlew();

            // Center of mass: se corre en Climbed (igual que Tecdroid) y regresa al original al salir.
            if (_mainRb != null)
            {
                if (CurrentSetpoint == ReefscapeSetpoints.Climbed)
                {
                    if (!_isCgShifted)
                    {
                        _mainRb.centerOfMass = new Vector3(climbedCenterOfMassX, _originalCenterOfMass.y, climbedCenterOfMassZ);
                        _isCgShifted = true;
                    }
                }
                else if (_isCgShifted)
                {
                    _mainRb.centerOfMass = _originalCenterOfMass;
                    _isCgShifted = false;
                }
            }
            UpdateRollers(intakePressed, outtakePressed, hasPiece);
            UpdateAudio(intakePressed, outtakePressed, hasPiece);
        }

        // Igual que Tecdroid: el pivot reduce su velocidad maxima mientras se mueve.
        private void UpdatePivotSlew()
        {
            float currentAngle = pivotJoint.GetSingleAxisAngle(JointAxis.X);

            if (Utils.WithinAngularRange(currentAngle, -_targetPivotAngle, 15f))
                pivotPid.Max = Mathf.Max(pivotPid.Max - (pivotStep * Time.fixedDeltaTime), pivotStep);
            else
                pivotPid.Max = Mathf.Min(pivotPid.Max + (pivotStep * Time.fixedDeltaTime), _originalPivotMax);
        }

        private void UpdateRollers(bool intakePressed, bool outtakePressed, bool hasPiece)
        {
            // Mientras se anota, la corrutina controla los rodillos.
            if (_isPlacing) return;

            bool hasAlgae = _algaeController.HasPiece();

            // Intake de alga: solo en LowAlgae/HighAlgae o el intake de piso (cuando brazo y elevador llegaron).
            bool algaeIntaking = intakePressed && !hasPiece && !_climbLocked && IsAlgaeRollerSetpoint()
                                 && (!IsGroundAlgaeIntakeSetpoint() || ArmAndElevatorReached(groundAlgaeIntake));
            // Processor: se invierte mientras se mantiene outtake con alga.
            bool processorEject = CurrentSetpoint == ReefscapeSetpoints.Processor && hasAlgae && outtakePressed;
            // Intake de coral: solo el AnimationRoller del end effector.
            bool coralIntaking = intakePressed && !hasPiece && !_climbLocked && IsCoralIntakeSetpoint();

            if (algaeIntaking)
            {
                SpinAlgaeRollers(algaeRollerRpm);
            }
            else if (processorEject)
            {
                SpinAlgaeRollers(-algaeRollerRpm);
            }
            else
            {
                StopAlgaeRollers();
            }

            // Los AnimationRollers se mueven cuando se mueven los de alga (mismo sentido, su propia velocidad).
            float animationSpeed = 0f;
            if (algaeIntaking) animationSpeed = animationRollerSpeed;
            else if (processorEject) animationSpeed = -animationRollerSpeed;
            else if (coralIntaking) animationSpeed = animationRollerSpeed;

            foreach (var wheel in animationRollers) { if (wheel != null) wheel.VelocityRoller(animationSpeed).useAxis(animationRollerAxis); }
        }

        // Audio de rodillos: al intakear o anotar (coral o alga). Stall: mientras hay alga en el robot.
        private void UpdateAudio(bool intakePressed, bool outtakePressed, bool hasPiece)
        {
            bool hasAlgae = _algaeController.HasPiece();

            bool intakeActive = intakePressed && !hasPiece && !_climbLocked
                                && (IsCoralIntakeSetpoint() || IsAlgaeRollerSetpoint());
            bool outtakeActive = (outtakePressed && hasPiece) || _isPlacing;
            bool rollersActive = intakeActive || outtakeActive;

            if (rollerSource != null)
            {
                if (rollersActive && !rollerSource.isPlaying) rollerSource.Play();
                else if (!rollersActive && rollerSource.isPlaying) rollerSource.Stop();
            }

            if (algaeStallSource != null)
            {
                if (hasAlgae && !algaeStallSource.isPlaying) algaeStallSource.Play();
                else if (!hasAlgae && algaeStallSource.isPlaying) algaeStallSource.Stop();
            }
        }

        // Rodillos de alga (GenericRoller): todos a la misma velocidad; el sentido sale del flip del prefab.
        private void SpinAlgaeRollers(float rpm)
        {
            foreach (var roller in algaeRollers) { if (roller != null) roller.OverrideRpm(rpm); }
        }

        private void StopAlgaeRollers()
        {
            foreach (var roller in algaeRollers) { if (roller != null) roller.Stop(); }
        }

        private void StopAllRollers()
        {
            foreach (var roller in algaeRollers) { if (roller != null) roller.Stop(); }
            foreach (var wheel in animationRollers) { if (wheel != null) wheel.VelocityRoller(0).useAxis(animationRollerAxis); }
            if (rollerSource != null) rollerSource.Stop();
            if (algaeStallSource != null) algaeStallSource.Stop();
        }

        private IEnumerator PlaceGamePiece(ReefscapeSetpoints lastSetpoint, bool releasingCoral)
        {
            _isPlacing = true;

            try
            {
                if (releasingCoral)
                {
                    _coralController.ReleaseGamePieceWithForce(CoralReleaseForce(lastSetpoint));
                }
                else
                {
                    // Outtake de alga: el elevador y el pivot se mueven lo serializado.
                    _elevatorRise = algaeOuttakeElevatorRise;
                    _pivotOffset = algaeOuttakePivotOffset;
                    _algaeController.ReleaseGamePieceWithForce(algaeReleaseForce);
                }

                // Corre al menos outtakeMinTime y espera a que la pieza salga (timeout 0.5s).
                // Los rodillos se reaplican cada frame: OverrideRpm de GenericRoller dura un solo paso de fisica.
                float timer = 0f;
                while (timer < outtakeMinTime ||
                       ((_coralController.currentStateNum != 0 || _algaeController.currentStateNum != 0) && timer < 0.5f))
                {
                    ApplyPlaceRollers(releasingCoral);
                    timer += Time.deltaTime;
                    yield return null;
                }
            }
            finally
            {
                StopAllRollers();
                _isPlacing = false;
            }
        }

        private void ApplyPlaceRollers(bool releasingCoral)
        {
            if (!releasingCoral)
            {
                SpinAlgaeRollers(-algaeRollerRpm);
            }

            foreach (var wheel in animationRollers) { if (wheel != null) wheel.VelocityRoller(-animationRollerSpeed).useAxis(animationRollerAxis); }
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

        // Brazo y elevador dentro de tolerancia de la pose indicada (feedback real, no tiempo fijo).
        private bool ArmAndElevatorReached(DEVOLTSetpoint pose)
        {
            if (pose == null) return false;

            float currentPivotAngle = pivotJoint.GetSingleAxisAngle(JointAxis.X);
            float currentElevatorHeight = elevator.GetElevatorHeight();

            // El target del joint va con flipDirection(), asi que el angulo medido esta en signo contrario a pivotAngle.
            bool armReached = Mathf.Abs(Mathf.DeltaAngle(currentPivotAngle, -pose.pivotAngle)) <= armTolerance;
            bool elevatorReached = Mathf.Abs(currentElevatorHeight - pose.elevatorHeight) <= elevatorTolerance;
            return armReached && elevatorReached;
        }

        private bool IsCoralIntakeSetpoint()
        {
            return CurrentSetpoint == ReefscapeSetpoints.Intake && CurrentRobotMode == ReefscapeRobotMode.Coral;
        }

        // Intake de piso de alga (GroundAlgaeIntake): rodillos y nodo.
        private bool IsGroundAlgaeIntakeSetpoint()
        {
            return CurrentSetpoint == ReefscapeSetpoints.Intake && CurrentRobotMode == ReefscapeRobotMode.Algae;
        }

        // Rodillos de alga: LowAlgae, HighAlgae y el intake de piso.
        private bool IsAlgaeRollerSetpoint()
        {
            return CurrentSetpoint is ReefscapeSetpoints.LowAlgae or ReefscapeSetpoints.HighAlgae || IsGroundAlgaeIntakeSetpoint();
        }

        private void SetSetpoint(DEVOLTSetpoint setpoint)
        {
            if (setpoint == null) return;

            _currentPose = setpoint;

            _targetElevatorHeight = setpoint.elevatorHeight;
            _targetPivotAngle = setpoint.pivotAngle;
            _targetClimberPivotAngle = setpoint.climberPivotAngle;
        }
    }
}
