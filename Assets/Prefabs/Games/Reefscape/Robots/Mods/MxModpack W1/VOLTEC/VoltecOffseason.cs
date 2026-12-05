using System;
using System.Collections;
using Games.Reefscape.Components;
using Games.Reefscape.Enums;
using Games.Reefscape.GamePieceSystem;
using Games.Reefscape.Robots;
using Games.Reefscape.Scoring.Scorers;
using MoSimCore.BaseClasses.GameManagement;
using MoSimCore.Enums;
using MoSimLib;
using RobotFramework.Components;
using RobotFramework.Controllers.GamePieceSystem;
using RobotFramework.Controllers.PidSystems;
using RobotFramework.Enums;
using RobotFramework.GamePieceSystem;
using UnityEngine;

namespace Prefabs.Reefscape.Robots.Mods.MexicoModpack._6647
{
    public class VoltecOffseasonTest : ReefscapeRobotBase
    {
        [Header("Components")]
        [SerializeField] private GenericElevator elevator;
        [SerializeField] private GenericJoint arm;
        [SerializeField] private GenericJoint groundIntake;
        [SerializeField] private GenericRoller[] intakeRollers;
        [SerializeField] private VoltecClimb climber;
        [SerializeField] private ClimbScorer scorer;

        [Header("PIDs")]
        [SerializeField] private PidConstants armPid;
        [SerializeField] private PidConstants intakePid;

        [Header("Coral Setpoints")]
        [SerializeField] private VoltecOffseasonSetpoint stow;
        [SerializeField] private VoltecOffseasonSetpoint coralStow;
        [SerializeField] private VoltecOffseasonSetpoint groundCoral;
        [Tooltip("Posicion fisica real (elevador + brazo) donde el end effector recibe el coral desde el chasis. " +
                 "El handoff se detecta comparando la posicion REAL de los mecanismos contra este setpoint (como el 6328), " +
                 "no con una secuencia animada de tiempos fijos.")]
        [SerializeField] private VoltecOffseasonSetpoint coralPickup;
        [SerializeField] private VoltecOffseasonSetpoint l2;
        [SerializeField] private VoltecOffseasonSetpoint l2Place;
        [SerializeField] private VoltecOffseasonSetpoint l3;
        [SerializeField] private VoltecOffseasonSetpoint l3Place;
        [SerializeField] private VoltecOffseasonSetpoint l4;
        [SerializeField] private VoltecOffseasonSetpoint l4Place;

        [Header("Algae Release")]
        [Tooltip("Segundos que el robot se queda en la pose de Place/Barge/Processor despues de soltar el alga " +
                 "(como Stuy) antes de regresar solo a Stow. Si el driver pide Intake o Stow, se salta la espera.")]
        [SerializeField] private float algaeReleaseStowDelay = 0.4f;

        [Header("L2 Sequence")]
        [Tooltip("Segundos entre girar el brazo y bajar el elevador al ir a L2 (solo L2, no L3/L4). " +
                 "Reemplaza el delay viejo donde el elevador y el brazo se movian juntos despues de esperar.")]
        [SerializeField] private float l2ArmToElevatorDelay = 0.2f;

        [Header("Algae Setpoints")]
        [SerializeField] private VoltecOffseasonSetpoint lowAlgae;
        [SerializeField] private VoltecOffseasonSetpoint lowAlgaeBack;
        [SerializeField] private VoltecOffseasonSetpoint highAlgae;
        [SerializeField] private VoltecOffseasonSetpoint highAlgaeBack;
        [SerializeField] private VoltecOffseasonSetpoint groundAlgae;
        [SerializeField] private VoltecOffseasonSetpoint algaeStow;
        [SerializeField] private VoltecOffseasonSetpoint processor;
        [SerializeField] private VoltecOffseasonSetpoint stack;
        [SerializeField] private VoltecOffseasonSetpoint bargeFront;
        [SerializeField] private VoltecOffseasonSetpoint bargeBack;

        [Header("Climb Setpoints")]
        [SerializeField] private VoltecOffseasonSetpoint climbPrep;
        [SerializeField] private VoltecOffseasonSetpoint climbed;

        [Header("Intake Components")]
        [SerializeField] private ReefscapeGamePieceIntake coralIntake;
        [SerializeField] private ReefscapeGamePieceIntake algaeIntake;

        [Header("Game Piece States")]
        [SerializeField] private string currentState;
        [SerializeField] private GamePieceState coralIntakeState;
        [SerializeField] private GamePieceState coralSecondSetpointState;
        [SerializeField] private GamePieceState coralThirdSetpointState;
        [SerializeField] private GamePieceState coralFourthSetpointState;
        [SerializeField] private GamePieceState coralChassisStowState;
        [SerializeField] private GamePieceState coralArmStowState;
        [SerializeField] private GamePieceState algaeStowState;
        [SerializeField] private GamePieceState algaeIntakeState;


        [Header("Intake Wheels")]
        [SerializeField] private GenericAnimationJoint[] intakeWheels;
        [SerializeField] private float intakeWheelSpeed = 300f;
        [SerializeField] private GenericAnimationJoint[] eEWheels;
        [SerializeField] private float eEWheelSpeed = 300f;
        [Tooltip("Un poco mas fuerte que eEWheelSpeed para que el algae se sienta con mas garra al intakear.")]
        [SerializeField] private float algaeIntakeRollerSpeed = 400f;

        [Header("EE Rollers Reverse")]
        [SerializeField] private GenericAnimationJoint[] eERollersReverse;

        [Header("Algae Stall Audio")]
        [SerializeField] private AudioSource algaeStallSource;
        [SerializeField] private AudioClip algaeStallAudio;

        [Header("Robot Audio")]
        [SerializeField] private AudioSource rollerSource;
        [SerializeField] private AudioClip intakeClip;
        [Tooltip("Segunda capa de sonido de intake (ej. IntakeDeeperSound), suena igual/junto con rollerSource.")]
        [SerializeField] private AudioSource rollerDeeperSource;
        [SerializeField] private AudioClip intakeDeeperClip;

        [Header("Coral Pickup Audio")]
        [Tooltip("Se reproduce UNA sola vez, justo cuando el elevador/brazo llegan fisicamente a coralPickup y ocurre el handoff.")]
        [SerializeField] private AudioSource coralPickupSource;
        [SerializeField] private AudioClip coralPickupClip;

        [Header("Colliders")]
        [SerializeField] private BoxCollider[] algaeDisableColliders;

        [Header("Auto Align Offsets")]
        [SerializeField] private float atSetpointOffset;
        [SerializeField] private float preAlignOffset;
        private ReefscapeAutoAlign _align;

        [Header("Target Positions")]
        private float _elevatorTargetHeight;
        private float _armTargetAngle;
        private float _intakeTargetAngle;

        [Header("Center of Mass")]
        [SerializeField] private bool addCenterOfMassX;
        [SerializeField] private bool addCenterOfMassZ;
        [SerializeField] private float climbedCenterOfMassX;
        [SerializeField] private float climbedCenterOfMassZ;
        private Rigidbody _mainRb;
        private Vector3 _originalCenterOfMass;
        private bool _isCgShifted;

        private bool _intakeSequenceRunning;
        private bool _disruptable;
        private bool wasCoral;
        private bool _isPlacingCoral;
        private bool _handoffSoundPlayed;
        private bool _l2SequenceRunning;
        private bool _l2SequenceComplete;
        private bool _prevHasAlgae;
        private bool _pendingStowAfterAlgae;
        private float _algaeReleaseTime;
        private bool _returnToStowAfterAlgae;
        private bool _startupStowPending;

        private ReefscapeSetpoints? _bufferedSetpoint;
        private bool bufferAlgeaState;


        public RobotGamePieceController<ReefscapeGamePiece, ReefscapeGamePieceData>.GamePieceControllerNode _coralController;
        public RobotGamePieceController<ReefscapeGamePiece, ReefscapeGamePieceData>.GamePieceControllerNode _algaeController;

        protected override void Start()
        {
            base.Start();

            arm.SetPid(armPid);
            groundIntake.SetPid(intakePid);

            _elevatorTargetHeight = stow.elevatorHeight;
            _armTargetAngle = stow.armAngle;
            _intakeTargetAngle = stow.intakeAngle;
            _startupStowPending = true;

            RobotGamePieceController.SetPreload(coralArmStowState);
            _coralController = RobotGamePieceController.GetPieceByName(ReefscapeGamePieceType.Coral.ToString());
            _algaeController = RobotGamePieceController.GetPieceByName(ReefscapeGamePieceType.Algae.ToString());
            _coralController.gamePieceStates = new[]
            {
                coralIntakeState, coralSecondSetpointState, coralThirdSetpointState, coralFourthSetpointState,
                coralChassisStowState, coralArmStowState
            };
            _coralController.intakes.Add(coralIntake);

            _algaeController.gamePieceStates = new[] { algaeStowState };
            _algaeController.intakes.Add(algaeIntake);

            _disruptable = true;
            _intakeSequenceRunning = false;
            wasCoral = false;
            _isPlacingCoral = false;
            _bufferedSetpoint = null;
            bufferAlgeaState = false;

            rollerSource.playOnAwake = false;
            rollerSource.clip = intakeClip;
            rollerSource.loop = true;
            rollerSource.Stop();

            rollerDeeperSource.playOnAwake = false;
            rollerDeeperSource.clip = intakeDeeperClip;
            rollerDeeperSource.loop = true;
            rollerDeeperSource.Stop();

            coralPickupSource.playOnAwake = false;
            coralPickupSource.loop = false;
            coralPickupSource.Stop();

            algaeStallSource.playOnAwake = false;
            algaeStallSource.clip = algaeStallAudio;
            algaeStallSource.loop = true;
            algaeStallSource.Stop();

            _mainRb = gameObject.GetComponent<Rigidbody>();
            _isCgShifted = false;
            if (_mainRb != null)
            {
                _originalCenterOfMass = _mainRb.centerOfMass;
            }
            else
            {
                Debug.LogWarning("ts isnt working btw???");
            }

            _align = gameObject.GetComponent<ReefscapeAutoAlign>();
            if (_align != null) _align.UseLegacyOffsets = true;
        }

        private void LateUpdate()
        {
            arm.UpdatePid(armPid);
            groundIntake.UpdatePid(intakePid);
        }

        private void FixedUpdate()
        {
            var readState = _coralController.GetCurrentState();
            if (readState != null)
            {
                currentState = readState.name;
            }

            // Si soltamos el alga en Barge o Processor y ya traemos un coral en el pipeline,
            // primero regresamos a Stow y de ahi seguimos con el handoff (antes se iba directo
            // desde la pose de Barge/Processor y el coral se teletransportaba).
            bool hasAlgaeNow = _algaeController.HasPiece();
            bool releasedAtScoringSpot =
                (LastSetpoint is ReefscapeSetpoints.Barge or ReefscapeSetpoints.Processor) ||
                (CurrentSetpoint is ReefscapeSetpoints.Barge or ReefscapeSetpoints.Processor);
            if (_prevHasAlgae && !hasAlgaeNow && releasedAtScoringSpot &&
                _coralController.HasPiece() && _coralController.currentStateNum != coralArmStowState.stateNum)
            {
                // Igual que Stuy: nos quedamos en la pose de Place mientras sale el alga.
                _pendingStowAfterAlgae = true;
                _algaeReleaseTime = Time.time;
                _bufferedSetpoint = null;
            }
            _prevHasAlgae = hasAlgaeNow;

            if (_pendingStowAfterAlgae)
            {
                bool driverPickedOtherSetpoint =
                    CurrentSetpoint != ReefscapeSetpoints.Place && CurrentSetpoint != ReefscapeSetpoints.Barge &&
                    CurrentSetpoint != ReefscapeSetpoints.Processor && CurrentSetpoint != ReefscapeSetpoints.Stow &&
                    CurrentSetpoint != ReefscapeSetpoints.Intake;

                if (hasAlgaeNow || !_coralController.HasPiece() || driverPickedOtherSetpoint)
                {
                    // Agarro otra alga, perdio el coral o el driver pidio otro setpoint: el driver manda.
                    _pendingStowAfterAlgae = false;
                }
                else if (Time.time - _algaeReleaseTime >= algaeReleaseStowDelay ||
                         CurrentSetpoint == ReefscapeSetpoints.Stow || CurrentSetpoint == ReefscapeSetpoints.Intake)
                {
                    // Paso la espera, o el driver ya pidio Stow/Intake: primero Stow, luego el handoff.
                    _pendingStowAfterAlgae = false;
                    _returnToStowAfterAlgae = true;
                    _bufferedSetpoint = null;
                    if (CurrentSetpoint is ReefscapeSetpoints.Place or ReefscapeSetpoints.Barge or ReefscapeSetpoints.Processor)
                    {
                        SetState(ReefscapeSetpoints.Stow);
                    }
                }
            }

            if (_coralController.HasPiece())
            {
                foreach (var roller in intakeRollers)
                {
                    roller.FlipRpm();
                }
            }

            _algaeController.SetTargetState(algaeStowState);

            if (_algaeController.HasPiece() || CurrentSetpoint == ReefscapeSetpoints.Barge)
            {
                if (CurrentRobotMode == ReefscapeRobotMode.Coral)
                {
                    wasCoral = true;
                }

                SetRobotMode(ReefscapeRobotMode.Algae);
            }
            else if (_coralController.HasPiece() && CurrentSetpoint == ReefscapeSetpoints.Place)
            {
                SetRobotMode(ReefscapeRobotMode.Coral);
            }

            if (_disruptable && bufferAlgeaState)
            {
                SetRobotMode(ReefscapeRobotMode.Algae);
                bufferAlgeaState = false;
            }

            if (_intakeSequenceRunning || _coralController.IntakeHasPieces(coralIntake))
            {
                if (CurrentSetpoint != ReefscapeSetpoints.Stow && CurrentSetpoint != ReefscapeSetpoints.Intake)
                {
                    _bufferedSetpoint = CurrentSetpoint;
                }
            }

            if (((_coralController.currentStateNum != coralArmStowState.stateNum && !_disruptable) &&
                 !_coralController.atTarget) || _intakeSequenceRunning)
            {
                if (!_disruptable && CurrentRobotMode != ReefscapeRobotMode.Coral && _intakeSequenceRunning &&
                    !_algaeController.HasPiece())
                {
                    bufferAlgeaState = true;
                    SetRobotMode(ReefscapeRobotMode.Coral);
                }
                else if (_disruptable && CurrentRobotMode != ReefscapeRobotMode.Coral)
                {
                    // Modo Algae en reposo (comportamiento original): no tocamos CurrentSetpoint,
                    // asi Barge/Processor/Place/outtake funcionan normal.
                }
                else if (CurrentRobotMode != ReefscapeRobotMode.Coral)
                {
                    // Modo Algae interrumpido (comportamiento original): forzamos a Stow.
                    SetState(ReefscapeSetpoints.Stow);
                }
                // Modo Coral (fix nuevo): no forzamos nada - IntakeSequence() maneja todo sin
                // pelearse con el Update() de la base (esto es lo que arreglaba el parpadeo).
            }

            if ((!_intakeSequenceRunning && CurrentSetpoint != ReefscapeSetpoints.Intake) && _bufferedSetpoint != null)
            {
                SetState(_bufferedSetpoint.Value);
                _bufferedSetpoint = null;
            }

            bool coralAtEE = _coralController.currentStateNum == coralArmStowState.stateNum && _coralController.atTarget;

            if (coralAtEE && CurrentRobotMode != ReefscapeRobotMode.Coral)
            {
                SetRobotMode(ReefscapeRobotMode.Coral);
            }

            UpdateIntakeAudio();

            if (CurrentSetpoint != ReefscapeSetpoints.L2)
            {
                _l2SequenceComplete = false;
            }

            if (CurrentSetpoint == ReefscapeSetpoints.Climbed) DriveController.SetDriveMp(0f);
            else if (CurrentSetpoint == ReefscapeSetpoints.Climb) DriveController.SetDriveMp(0.5f);
            else if (CurrentSetpoint is ReefscapeSetpoints.Barge || LastSetpoint == ReefscapeSetpoints.Barge) DriveController.SetDriveMp(0.8f);
            else DriveController.SetDriveMp(1);

            // Fase de inicio: mientras el driver no pida otro setpoint, el brazo se queda en la pose
            // stow (no brinca a coralStow al llegar). En cuanto el driver pide cualquier otro setpoint,
            // la fase termina y stow nunca vuelve a usarse; Stow pasa a coralStow / algaeStow como siempre.
            if (_startupStowPending)
            {
                SetSetpoint(stow);

                if (CurrentSetpoint != ReefscapeSetpoints.Stow)
                {
                    _startupStowPending = false;
                }
            }

            switch (CurrentSetpoint)
            {
                case ReefscapeSetpoints.Stow:
                    if (!_startupStowPending && (!_intakeSequenceRunning || _coralController.HasPiece()))
                    {
                        SetSetpoint(_algaeController.HasPiece() ? algaeStow : coralStow);
                    }

                    climber.NotClimbing();
                    break;

                case ReefscapeSetpoints.Intake:
                    if (CurrentRobotMode == ReefscapeRobotMode.Algae && !_algaeController.HasPiece())
                    {
                        SetSetpoint(groundAlgae);
                        _algaeController.RequestIntake(algaeIntake, IntakeAction.IsPressed() && !coralAtEE);
                        _algaeController.SetTargetState(algaeStowState);
                        SpinEERollers(algaeIntakeRollerSpeed);
                    }

                    break;

                case ReefscapeSetpoints.Place:
                    if (LastSetpoint == ReefscapeSetpoints.Stow && coralAtEE)
                    {
                        SetState(ReefscapeSetpoints.Stow);
                        break;
                    }

                    if (_algaeController.HasPiece())
                    {
                        _algaeController.ReleaseGamePieceWithForce(new Vector3(0, 4f, 0));
                        if (wasCoral)
                        {
                            SetRobotMode(ReefscapeRobotMode.Coral);
                            wasCoral = false;
                        }
                    }
                    else if (CurrentRobotMode != ReefscapeRobotMode.Algae &&
                             _coralController.currentStateNum == coralArmStowState.stateNum && !_isPlacingCoral)
                    {
                        StartCoroutine(PlaceCoral());
                    }
                    else if (_isPlacingCoral)
                    {
                        switch (LastSetpoint)
                        {
                            case ReefscapeSetpoints.L4:
                                SetSetpoint(l4Place);
                                break;
                            case ReefscapeSetpoints.L3:
                                SetSetpoint(l3Place);
                                break;
                            case ReefscapeSetpoints.L2:
                                SetSetpoint(l2Place);
                                break;
                        }
                    }

                    if (OuttakeAction.IsPressed())
                    {
                        switch (LastSetpoint)
                        {
                            case ReefscapeSetpoints.Barge:
                            case ReefscapeSetpoints.Processor:
                            case ReefscapeSetpoints.L4:
                            case ReefscapeSetpoints.L3:
                            case ReefscapeSetpoints.L2:
                                float outSpeed = FacingReef ? -eEWheelSpeed : eEWheelSpeed;
                                SpinEERollers(outSpeed);
                                break;
                        }
                    }

                    break;

                case ReefscapeSetpoints.L1:
                    // El robot real no puede hacer L1 con coral - lo mandamos a Stow.
                    SetState(ReefscapeSetpoints.Stow);
                    break;

                case ReefscapeSetpoints.L2:
                    if (!_l2SequenceRunning && !_l2SequenceComplete)
                    {
                        StartCoroutine(GoToL2Sequence());
                    }
                    break;

                case ReefscapeSetpoints.LowAlgae:
                    SetSetpoint(FacingReef ? lowAlgae : lowAlgaeBack);
                    _algaeController.RequestIntake(algaeIntake, IntakeAction.IsPressed() && !coralAtEE);
                    _algaeController.SetTargetState(algaeStowState);
                    if (IntakeAction.IsPressed())
                    {
                        SpinEERollers(algaeIntakeRollerSpeed);
                    }

                    break;

                case ReefscapeSetpoints.L3:
                    SetSetpoint(l3);
                    break;

                case ReefscapeSetpoints.HighAlgae:
                    SetSetpoint(FacingReef ? highAlgae : highAlgaeBack);
                    _algaeController.RequestIntake(algaeIntake, IntakeAction.IsPressed() && !coralAtEE);
                    _algaeController.SetTargetState(algaeStowState);
                    if (IntakeAction.IsPressed())
                    {
                        SpinEERollers(algaeIntakeRollerSpeed);
                    }

                    break;

                case ReefscapeSetpoints.L4:
                    SetSetpoint(l4);
                    break;

                case ReefscapeSetpoints.Stack:
                    SetSetpoint(stack);
                    _algaeController.RequestIntake(algaeIntake, IntakeAction.IsPressed() && !coralAtEE);
                    _algaeController.SetTargetState(algaeStowState);
                    if (IntakeAction.IsPressed())
                    {
                        SpinEERollers(algaeIntakeRollerSpeed);
                    }

                    break;

                case ReefscapeSetpoints.Barge:
                {
                    VoltecOffseasonSetpoint targetBarge = FacingBarge() ? bargeFront : bargeBack;
                    SetSetpoint(targetBarge);
                    break;
                }


                case ReefscapeSetpoints.Climb:
                    SetSetpoint(climbPrep);
                    climber.Climb();
                    break;

                case ReefscapeSetpoints.Climbed:
                    SetSetpoint(climbed);
                    climber.NotClimbing();
                    climber.RetractArm();
                    break;

                case ReefscapeSetpoints.Processor:
                    SetSetpoint(processor);
                    break;

                default:
                    throw new ArgumentOutOfRangeException();
            }

            IntakeSequence();

            SetSetpoints();

            bool isGroundAlgaeIntake = CurrentRobotMode == ReefscapeRobotMode.Algae && CurrentSetpoint == ReefscapeSetpoints.Intake;
            bool isReefAlgaeIntake = (CurrentSetpoint == ReefscapeSetpoints.LowAlgae && IntakeAction.IsPressed()) || (CurrentSetpoint == ReefscapeSetpoints.HighAlgae && IntakeAction.IsPressed()) || (CurrentSetpoint == ReefscapeSetpoints.Stack && IntakeAction.IsPressed());

            if (isGroundAlgaeIntake)
            {
                // Ground algae: nunca apagar los colliders, incluso ya con el alga agarrada.
                // El RequestIntake para este caso ya se maneja arriba en el case Intake.
                ToggleAlgaeColliders(true);
            }
            else if (isReefAlgaeIntake)
            {
                ToggleAlgaeColliders(false);
                _algaeController.RequestIntake(algaeIntake, true);
            }
            else
            {
                ToggleAlgaeColliders(true);
                _algaeController.RequestIntake(algaeIntake, false);
            }

            if (scorer.AutoClimbTriggered && CurrentSetpoint == ReefscapeSetpoints.Climb && climber.WingsOpen())
            {
                climber.PlayClick();
                SetState(ReefscapeSetpoints.Climbed);
            }
            else if (!scorer.AutoClimbTriggered && CurrentSetpoint == ReefscapeSetpoints.Climbed)
            {
                SetState(ReefscapeSetpoints.Climb);
            }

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


            UpdateAutoAlign();
        }

        private IEnumerator PlaceCoral()
        {
            _isPlacingCoral = true;

            switch (LastSetpoint)
            {
                case ReefscapeSetpoints.L4:
                    SetSetpoint(l4Place);
                    yield return new WaitForSeconds(0.1f);
                    yield return new WaitUntil(() => _coralController.ReleaseGamePieceWithForce(new Vector3(0, 0, 0)));

                    break;
                case ReefscapeSetpoints.L3:
                    SetSetpoint(l3Place);
                    yield return new WaitUntil(() =>
                        _coralController.ReleaseGamePieceWithForce(new Vector3(0, 0.5f, FacingReef ? 2.5f : -2.5f)));

                    break;
                case ReefscapeSetpoints.L2:
                    SetSetpoint(l2Place);
                    yield return new WaitUntil(() =>
                        _coralController.ReleaseGamePieceWithForce(new Vector3(0, 0.5f, FacingReef ? 2.5f : -2.5f)));

                    break;
            }

            // Bugfix: antes esto solo se limpiaba dentro de IntakeSequence() cuando soltabas el
            // boton de intake. Si scoreas y casi al instante ya vas picando el siguiente coral
            // (sin soltar el boton entre medio), ese reset nunca corria y _isPlacingCoral se
            // quedaba pegado en true - el siguiente coral llegaba a la garra pero nunca se
            // volvia a llamar StartCoroutine(PlaceCoral()), asi que se quedaba atorado sin poder
            // soltarse. Limpiarlo aqui, justo cuando la corrutina termina, lo hace inmediato y
            // no depende del boton de intake.
            _isPlacingCoral = false;
        }

        private IEnumerator GoToL2Sequence()
        {
            _l2SequenceRunning = true;

            // 1. Primero gira todo el brazo a L2 (el elevador se queda donde esta por ahora).
            _armTargetAngle = l2.armAngle;
            _intakeTargetAngle = l2.intakeAngle;

            yield return new WaitForSeconds(l2ArmToElevatorDelay);

            // 2. Ya paso el tiempo: baja el elevador (solo si seguimos en L2, por si el driver cambio de setpoint).
            if (CurrentSetpoint == ReefscapeSetpoints.L2)
            {
                _elevatorTargetHeight = l2.elevatorHeight;
            }

            _l2SequenceRunning = false;
            _l2SequenceComplete = true;
        }

        private bool FacingBarge()
        {
            return (transform.position.x > 0 && transform.rotation.eulerAngles.y > 180) ||
                   (transform.position.x <= 0 && transform.rotation.eulerAngles.y <= 180);
        }

        // Spins eEWheels at `speed` and eERollersReverse at the opposite speed,
        // so the reverse set always turns the other way (useful to center a piece
        // instead of pushing it to one side when both wheel sets grip it).
        // NOTE: this Voltec's EE rollers spin on the Z axis, not Y.
        private void SpinEERollers(float speed)
        {
            foreach (var wheel in eEWheels)
                wheel.VelocityRoller(speed).useAxis(JointAxis.Z);
            foreach (var wheel in eERollersReverse)
                wheel.VelocityRoller(-speed).useAxis(JointAxis.Z);
        }

        private void IntakeSequence()
        {
            if (!IntakeAction.IsPressed())
            {
                _intakeSequenceRunning = false;
                if (!_coralController.HasPiece())
                {
                    _disruptable = true;
                    if (_isPlacingCoral)
                    {
                        _isPlacingCoral = false;
                    }
                }
            }

            if (_returnToStowAfterAlgae)
            {
                if (_algaeController.HasPiece() || !_coralController.HasPiece() ||
                    (CurrentSetpoint != ReefscapeSetpoints.Stow && CurrentSetpoint != ReefscapeSetpoints.Intake))
                {
                    // Agarro otra alga, perdio el coral o el driver pidio otro setpoint: soltamos la compuerta.
                    _returnToStowAfterAlgae = false;
                }
                else
                {
                    // Esperamos en Stow; el handoff del coral NO avanza hasta llegar fisicamente.
                    SetSetpoint(coralStow);

                    bool armAtStow = Utils.WithinAngularRange(arm.GetSingleAxisAngle(JointAxis.X), coralStow.armAngle, 5f);
                    bool elevatorAtStow = Utils.InRange(elevator.GetElevatorHeight(), coralStow.elevatorHeight, 2f);
                    if (armAtStow && elevatorAtStow)
                    {
                        _returnToStowAfterAlgae = false;
                    }

                    return;
                }
            }

            if (CurrentRobotMode == ReefscapeRobotMode.Coral ||
                (_algaeController.HasPiece() && CurrentRobotMode == ReefscapeRobotMode.Algae))
            {
                if (CurrentSetpoint != ReefscapeSetpoints.HighAlgae && CurrentSetpoint != ReefscapeSetpoints.LowAlgae &&
                    CurrentSetpoint != ReefscapeSetpoints.Barge && CurrentSetpoint != ReefscapeSetpoints.Place)
                {
                    bool hasAlgae = _algaeController.HasPiece();
                    // Pickup fix (no viene del legacy): si ya traes un coral en cualquier punto del
                    // pipeline (HasPiece true desde que lo agarra del piso hasta que llega al EE) y
                    // vuelves a pedir intake, el controller recibe dos SetTargetState encontrados y
                    // el coral se "teletransporta" de chassisStow a armStow. Bloquear por su propia
                    // pieza evita esa race condition. Trade-off conocido: mientras el coral sigue en
                    // camino (HasPiece ya en true pero aun no llega al EE), soltar y volver a apretar
                    // el boton de intake de piso no hace nada hasta que termine ese viaje - se puede
                    // sentir como que el intake de piso "no responde". Si eso te sigue pasando,
                    // dime y lo afinamos (por ejemplo bloqueando solo a partir de cierto currentStateNum
                    // en vez de HasPiece() completo).
                    _coralController.RequestIntake(coralIntake, IntakeAction.IsPressed() && !_coralController.HasPiece());

                    if (IntakeAction.IsPressed() ||
                        (_coralController.HasPiece() && _coralController.currentStateNum != coralArmStowState.stateNum))
                    {
                        _disruptable = false;
                        _intakeSequenceRunning = true;

                        _armTargetAngle = hasAlgae ? _armTargetAngle : groundCoral.armAngle;
                        _elevatorTargetHeight = hasAlgae ? _elevatorTargetHeight : groundCoral.elevatorHeight;
                        _intakeTargetAngle = groundCoral.intakeAngle;

                        _coralController.SetTargetState(_coralController.currentStateNum switch
                        {
                            0 => nameof(coralIntakeState),
                            1 => nameof(coralSecondSetpointState),
                            2 => nameof(coralThirdSetpointState),
                            3 => nameof(coralFourthSetpointState),
                            4 => nameof(coralChassisStowState),
                            _ => _coralController.movingTo
                        });

                        if (BaseGameManager.Instance.RobotState == RobotState.Enabled &&
                            Mathf.Approximately(_intakeTargetAngle, groundCoral.intakeAngle) && _coralController.currentStateNum < 5)
                        {
                            foreach (var wheel in intakeWheels)
                            {
                                wheel.VelocityRoller(intakeWheelSpeed).useAxis(JointAxis.X);
                            }
                        }

                        bool atChassisStow = _coralController.currentStateNum == coralChassisStowState.stateNum &&
                                              _coralController.atTarget;

                        // Handoff fisico y realista (igual que el 6328): en vez de una corrutina que
                        // scriptea bajar el elevador, esperar tiempos fijos y volver a subir, movemos
                        // el brazo/elevador a la posicion REAL de entrega (coralPickup) y solo avanzamos
                        // el estado de la pieza cuando los mecanismos YA estan fisicamente ahi. Nada de
                        // animaciones ni WaitForSeconds - se detecta con la posicion real del elevador
                        // y del brazo en cada FixedUpdate.
                        if (atChassisStow && !hasAlgae)
                        {
                            _armTargetAngle = coralPickup.armAngle;
                            _elevatorTargetHeight = coralPickup.elevatorHeight;
                            _intakeTargetAngle = coralStow.intakeAngle;

                            bool canHandoff =
                                Utils.InRange(elevator.GetElevatorHeight(), coralPickup.elevatorHeight, 1f) &&
                                Utils.WithinAngularRange(arm.GetSingleAxisAngle(JointAxis.X), coralPickup.armAngle, 5f);

                            if (canHandoff)
                            {
                                _coralController.SetTargetState(coralArmStowState);

                                if (!_handoffSoundPlayed && coralPickupSource != null && coralPickupClip != null)
                                {
                                    coralPickupSource.PlayOneShot(coralPickupClip);
                                    _handoffSoundPlayed = true;
                                }

                                SpinEERollers(eEWheelSpeed);
                            }

                            _disruptable = true;
                        }
                        else if (atChassisStow && hasAlgae)
                        {
                            // Con algae ya en el robot nos quedamos esperando en el chasis, igual que antes.
                            _disruptable = true;
                        }
                        else
                        {
                            _handoffSoundPlayed = false;
                        }

                        bool atArmStow = _coralController.atTarget && _coralController.currentStateNum == coralArmStowState.stateNum;
                        if (atArmStow)
                        {
                            _armTargetAngle = coralStow.armAngle;
                            _elevatorTargetHeight = coralStow.elevatorHeight;
                            SetState(ReefscapeSetpoints.Stow);
                            _intakeSequenceRunning = false;
                            _handoffSoundPlayed = false;
                        }
                    }
                    else if ((_coralController.atTarget && _coralController.currentStateNum == coralArmStowState.stateNum) &&
                             _intakeSequenceRunning)
                    {
                        SetState(ReefscapeSetpoints.Stow);
                        _intakeSequenceRunning = false;
                    }
                }
            }
        }

        private void ToggleAlgaeColliders(bool enable)
        {
            if (algaeDisableColliders == null) return;

            foreach (var collider in algaeDisableColliders)
            {
                if (collider != null)
                {
                    collider.enabled = enable;
                }
            }
        }

        private void UpdateIntakeAudio()
        {
            if (BaseGameManager.Instance.RobotState == RobotState.Disabled)
            {
                if (rollerSource.isPlaying || rollerDeeperSource.isPlaying || algaeStallSource.isPlaying)
                {
                    rollerSource.Stop();
                    rollerDeeperSource.Stop();
                    algaeStallSource.Stop();
                }

                return;
            }

            var intakeAudioActive = (IntakeAction.IsPressed() && _coralController.currentStateNum != coralArmStowState.stateNum)
                                     || OuttakeAction.IsPressed()
                                     || (_coralController.HasPiece()
                                         && _coralController.currentStateNum != coralChassisStowState.stateNum
                                         && _coralController.currentStateNum != coralArmStowState.stateNum);
            if (!rollerSource.isPlaying && intakeAudioActive)
            {
                rollerSource.Play();
            }
            else if (rollerSource.isPlaying && !intakeAudioActive)
            {
                rollerSource.Stop();
            }

            if (!rollerDeeperSource.isPlaying && intakeAudioActive)
            {
                rollerDeeperSource.Play();
            }
            else if (rollerDeeperSource.isPlaying && !intakeAudioActive)
            {
                rollerDeeperSource.Stop();
            }

            if (_algaeController.HasPiece() && !algaeStallSource.isPlaying)
            {
                algaeStallSource.Play();
            }
            else if (!_algaeController.HasPiece() && algaeStallSource.isPlaying)
            {
                algaeStallSource.Stop();
            }
        }

        private void UpdateAutoAlign()
        {
            if (_align == null) return; // Falta el componente ReefscapeAutoAlign en el GameObject de Voltec (revisar en el Inspector)

            bool isCoralSetpoint = CurrentSetpoint == ReefscapeSetpoints.L2 ||
                                    CurrentSetpoint == ReefscapeSetpoints.L3 ||
                                    CurrentSetpoint == ReefscapeSetpoints.L4;

            if ((AtSetpoint() && isCoralSetpoint) || CurrentSetpoint == ReefscapeSetpoints.LowAlgae ||
                CurrentSetpoint == ReefscapeSetpoints.HighAlgae || CurrentSetpoint == ReefscapeSetpoints.Place)
            {
                _align.SetOffset(new ReefscapeAutoAlign.Offset(new Vector3(-0.1f, 0, atSetpointOffset) * 0.0254f));
            }
            else
            {
                _align.SetOffset(new ReefscapeAutoAlign.Offset(new Vector3(-0.1f, 0, preAlignOffset) * 0.0254f));
            }
        }

        private bool AtSetpoint(VoltecOffseasonSetpoint stp)
        {
            return
                Utils.InRange(elevator.GetElevatorHeight(), stp.elevatorHeight, 2f) &&
                Utils.InAngularRange(arm.GetSingleAxisAngle(JointAxis.X), stp.armAngle, 2f);
        }

        private bool AtSetpoint()
        {
            return
                Utils.InRange(elevator.GetElevatorHeight(), _elevatorTargetHeight, 7f) &&
                Utils.InAngularRange(arm.GetSingleAxisAngle(JointAxis.X), _armTargetAngle, 20f);
        }

        private void SetSetpoint(VoltecOffseasonSetpoint setpoint)
        {
            _armTargetAngle = setpoint.armAngle;
            _elevatorTargetHeight = setpoint.elevatorHeight;
            _intakeTargetAngle = setpoint.intakeAngle;
        }

        private void SetSetpoints()
        {
            // No noWrap: el brazo debe poder girar hasta atras (rango completo).
            // noWrap(135): tu rango util es -180..0..+90 (arco de 270 grados pasando por el 0).
            // El arco sin usar es +90..180/-180 (90 grados) - 135 esta justo a la mitad de esa zona muerta.
            // Esto evita que el PID intente el "camino corto" que cruza el limite fisico y causa el teletransporte.
            arm.SetTargetAngle(_armTargetAngle).withAxis(JointAxis.X).noWrap(135f);

            elevator.SetTarget(_elevatorTargetHeight);

            groundIntake.SetTargetAngle(_intakeTargetAngle).withAxis(JointAxis.X);
        }
    }
}