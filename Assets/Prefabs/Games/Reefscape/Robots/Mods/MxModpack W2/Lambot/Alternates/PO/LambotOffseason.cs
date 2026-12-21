using System;
using System.Collections;
using Games.Reefscape.Enums;
using Games.Reefscape.GamePieceSystem;
using Games.Reefscape.Robots;
using Games.Reefscape.Scoring.Scorers;
using MoSimCore.BaseClasses.GameManagement;
using MoSimCore.Enums;
using MoSimLib;
using RobotFramework.Components;
using RobotFramework.Controllers.Drivetrain;
using RobotFramework.Controllers.GamePieceSystem;
using RobotFramework.Controllers.PidSystems;
using RobotFramework.Enums;
using RobotFramework.GamePieceSystem;
using UnityEngine;

namespace Prefabs.Reefscape.Robots.Mods.Lambot._9978
{
    public class LambotOffseason : ReefscapeRobotBase
    {
        [Header("Components")]
        [SerializeField] private GenericElevator elevator;
        [SerializeField] private GenericJoint arm;
        [SerializeField] private GenericJoint groundIntake;
        [SerializeField] private GenericRoller[] intakeRollers;
        [SerializeField] private LambotAutoAlign autoAlign;
        
        
        [Header("PIDS")]
        [SerializeField] private PidConstants armPid;
        [SerializeField] private PidConstants intakePid;

        [Header("coral Setpoints")] 
        [SerializeField] private LambotOffseasonSetpoint stow;
        [SerializeField] private LambotOffseasonSetpoint coralStow;
        [SerializeField] private LambotOffseasonSetpoint groundCoral;
        [SerializeField] private LambotOffseasonSetpoint L1;
        [SerializeField] private LambotOffseasonSetpoint L1High;
        [SerializeField] private LambotOffseasonSetpoint L2;
        [SerializeField] private LambotOffseasonSetpoint L2Place;
        [SerializeField] private LambotOffseasonSetpoint L3;
        [SerializeField] private LambotOffseasonSetpoint L3Place;
        [SerializeField] private LambotOffseasonSetpoint L4;
        [SerializeField] private LambotOffseasonSetpoint L4Place;
        
        [Header("algae Setpoints")]
        [SerializeField] private LambotOffseasonSetpoint lowAlgae;
        [SerializeField] private LambotOffseasonSetpoint highAlgae;
        [SerializeField] private LambotOffseasonSetpoint bargeFront;
        [SerializeField] private LambotOffseasonSetpoint bargeBack;
        [SerializeField] private LambotOffseasonSetpoint groundAlgae;
        [SerializeField] private LambotOffseasonSetpoint algaeStow;
        [SerializeField] private LambotOffseasonSetpoint processor;
        [SerializeField] private LambotOffseasonSetpoint Stack;
        

        
        [Header("Intake Componenets")]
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
        
        [Header("Auto Align Offsets")]
        [SerializeField] private Vector3 initialAutoAlignOffset;
        [SerializeField] private Vector3 algaeAutoAlignOffset;
        [SerializeField] private Vector3 algaeAutoAlignOffsetAlt;  // Add this line
        [SerializeField] private Vector3 l4AutoAlignOffset;
        [SerializeField] private Vector3 l3AutoAlignOffset;
        [SerializeField] private Vector3 l2AutoAlignOffset;
        [SerializeField] private Vector3 bargeAutoAlignOffset;
        
        [Header("Intake Wheels")] [SerializeField]
        private GenericAnimationJoint[] intakeWheels;
        [SerializeField] private float intakeWheelSpeed = 300f;
        [SerializeField]private GenericAnimationJoint[] eEWheels;
        [SerializeField] private float eEWheelSpeed = 300f;

        [Header("EE Rollers Reverse")]
        [SerializeField] private GenericAnimationJoint[] eERollersReverse;


        
        [Header("Algae Stall Audio")]
        [SerializeField] private AudioSource algaeStallSource;
        [SerializeField] private AudioClip algaeStallAudio;
        
        [Header("Robot Audio")]
        [SerializeField] private AudioSource rollerSource;
        [SerializeField] private AudioClip intakeClip;
        
        [Header("Arm Audio Settings")] [SerializeField]
        private AudioSource armSource;

        [SerializeField] private AudioClip armAudio;
        [SerializeField] private float armAudioMinSpeed = 2f;
        [SerializeField] private float armAudioMaxSpeed = 100f;
        [SerializeField] private Vector2 pitchRange = new(0.7f, 1.5f);
        [SerializeField] private Vector2 volumeRange = new(0.1f, 1f);
        [Range(0, 1)] [SerializeField] private float speedSmoothing = 0.1f;
        private float _previousArmAngle;
        private float _smoothedArmSpeed;

        public RobotGamePieceController<ReefscapeGamePiece, ReefscapeGamePieceData>.GamePieceControllerNode _coralController;
        public RobotGamePieceController<ReefscapeGamePiece, ReefscapeGamePieceData>.GamePieceControllerNode _algaeController;
        
        [Header("Target Positions")]
        private float _elevatorTargetHeight;
        private float _armTargetAngle;
        private float _intakeTargetAngle;

        [SerializeField] private float noWrapAngle;

        private bool _intakeSequenceRunning;
        private bool _disruptable;
        private bool wasCoral;
        private bool _isPlacingCoral;

        private float _delay;
        private ReefscapeSetpoints? _bufferedSetpoint;
        private bool bufferAlgeaState;
        private bool _facingBarge;

        private bool armNearTarget;



        private DriveController driveController;

        // Start is called before the first frame update

        void Start()
        {
            base.Start();

            
            superCycler = true;
            
            arm.SetPid(armPid);
            groundIntake.SetPid(intakePid);


            _elevatorTargetHeight = 0;
            _armTargetAngle = stow.armAngle;
            _intakeTargetAngle = stow.intakeAngle;
                        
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
            _delay = 200; //its backwards I dont know why
            armNearTarget = false;

            rollerSource.playOnAwake = false;
            rollerSource.clip = intakeClip;
            rollerSource.loop = true;
            rollerSource.Stop();

            algaeStallSource.playOnAwake = false;
            algaeStallSource.clip = algaeStallAudio;
            algaeStallSource.loop = true;
            algaeStallSource.Stop();
            
            armSource.clip = armAudio;
            armSource.loop = true;
            armSource.playOnAwake = false;
            armSource.Stop();
                
            driveController = gameObject.GetComponent<DriveController>();



        }

        // Update is called once per frame
        private void LateUpdate()
        {
            arm.UpdatePid(armPid);
            groundIntake.UpdatePid(intakePid);
        }

        private void FixedUpdate()
        {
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
                }
                else
                {
                    SetState(ReefscapeSetpoints.Stow);
                }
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
            
            if ((AutoAlignLeftAction.triggered || AutoAlignRightAction.triggered) &&
                Utils.InAngularRange(arm.GetSingleAxisAngle(JointAxis.X), coralStow.armAngle, 1))
            {
                autoAlign.offset = initialAutoAlignOffset;
            }
            
            UpdateIntakeAudio();
            if (CurrentSetpoint is ReefscapeSetpoints.Barge || LastSetpoint == ReefscapeSetpoints.Barge) DriveController.SetDriveMp(0.9f);
            else DriveController.SetDriveMp(1);


            switch (CurrentSetpoint)
            {
                case ReefscapeSetpoints.Stow:
                    if (!_intakeSequenceRunning || _coralController.HasPiece())
                    {
                        SetSetpoint(_algaeController.HasPiece()
                            ? algaeStow
                            : coralStow);
                    }

                    break;
                case ReefscapeSetpoints.Intake:
                    if (CurrentRobotMode == ReefscapeRobotMode.Algae && !_algaeController.HasPiece())
                    {
                        SetSetpoint(groundAlgae);
                        _algaeController.RequestIntake(algaeIntake, IntakeAction.IsPressed() && !coralAtEE);
                        _algaeController.SetTargetState(algaeStowState);
                        SpinEERollers(eEWheelSpeed);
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
                        _algaeController.ReleaseGamePieceWithForce(new Vector3(0, 3f, 0));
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
                        // Maintain place position after coral is released
                        switch (LastSetpoint)
                        {
                            case ReefscapeSetpoints.L4:
                                autoAlign.offset = l4AutoAlignOffset;
                                SetSetpoint(L4Place);
                                break;
                            case ReefscapeSetpoints.L3:
                                autoAlign.offset = l3AutoAlignOffset;
                                SetSetpoint(L3Place);
                                break;
                            case ReefscapeSetpoints.L2:
                                autoAlign.offset = l2AutoAlignOffset;
                                SetSetpoint(L2Place);
                                break;
                        }
                    }
                    if (OuttakeAction.IsPressed())
                    {
                        switch (LastSetpoint)
                        {
                            case  ReefscapeSetpoints.Barge:
                            case  ReefscapeSetpoints.Processor:
                            case  ReefscapeSetpoints.L4:
                            case  ReefscapeSetpoints.L3:
                            case  ReefscapeSetpoints.L2:
                            case  ReefscapeSetpoints.L1:
                                SpinEERollers(-eEWheelSpeed);
                                break;
                        }

                    }
                    break;
                
                case ReefscapeSetpoints.L1:
                    SetSetpoint(L1);
                    break;
                case ReefscapeSetpoints.L2:
                    autoAlign.offset =
                        Utils.InAngularRange(arm.GetSingleAxisAngle(JointAxis.X), L2.armAngle, 20)
                            ? l2AutoAlignOffset
                            : initialAutoAlignOffset;
                    SetSetpoint(L2);
                    break;
                case ReefscapeSetpoints.LowAlgae:
                {
                    bool flip = ComputeAlignFlip();
                    if (AutoAlignLeftAction.IsPressed())
                        autoAlign.offset = !flip ? algaeAutoAlignOffset : algaeAutoAlignOffsetAlt;
                    else if (AutoAlignRightAction.IsPressed())
                        autoAlign.offset = !flip ? algaeAutoAlignOffsetAlt : algaeAutoAlignOffset;

                    SetSetpoint(lowAlgae);
                    _algaeController.RequestIntake(algaeIntake, IntakeAction.IsPressed() && !coralAtEE);
                    _algaeController.SetTargetState(algaeStowState);
                    if (IntakeAction.IsPressed())
                    {
                        SpinEERollers(eEWheelSpeed);
                    }
                    break;
                }
                case ReefscapeSetpoints.L3:
                    autoAlign.offset = FacingReef
                        ? Utils.InAngularRange(arm.GetSingleAxisAngle(JointAxis.X), L3.armAngle, 20)
                            ? l3AutoAlignOffset
                            : initialAutoAlignOffset
                        : l3AutoAlignOffset;
                    SetSetpoint(L3);
                    break;
                case ReefscapeSetpoints.HighAlgae:
                {
                    bool flip = ComputeAlignFlip();
                    if (AutoAlignLeftAction.IsPressed())
                        autoAlign.offset = !flip ? algaeAutoAlignOffset : algaeAutoAlignOffsetAlt;
                    else if (AutoAlignRightAction.IsPressed())
                        autoAlign.offset = !flip ? algaeAutoAlignOffsetAlt : algaeAutoAlignOffset;

                    if (IntakeAction.IsPressed())
                    {
                        SpinEERollers(eEWheelSpeed);
                    }
                    SetSetpoint(highAlgae);
                    _algaeController.RequestIntake(algaeIntake, IntakeAction.IsPressed() && !coralAtEE);
                    _algaeController.SetTargetState(algaeStowState);
                    break;
                }
                case ReefscapeSetpoints.L4:
                    autoAlign.offset = FacingReef
                        ? Utils.InAngularRange(arm.GetSingleAxisAngle(JointAxis.X), L4.armAngle, 20)
                            ? l4AutoAlignOffset
                            : initialAutoAlignOffset
                        : l4AutoAlignOffset;
                    SetSetpoint(L4);
                    break;
                case ReefscapeSetpoints.Stack:
                    SetSetpoint(Stack);
                    
                    _algaeController.RequestIntake(
                        algaeIntake,
                        IntakeAction.IsPressed() && !coralAtEE
                    );

                    _algaeController.SetTargetState(algaeStowState);
                    
                    if (IntakeAction.IsPressed())
                    {
                        SpinEERollers(eEWheelSpeed);
                    }
                    break;
                case ReefscapeSetpoints.Barge:
                    autoAlign.bargeOffset = bargeAutoAlignOffset;
                    CheckFacingBarge();
    
                    LambotOffseasonSetpoint targetBargeSetpoint = _facingBarge ? bargeFront : bargeBack;
    
                    // Get current elevator height
                    float currentElevHeight = elevator.GetElevatorHeight();
                    float targetBargeElevHeight = targetBargeSetpoint.elevatorHeight;
    
                    // Check if elevator is near target height (within 1 inch tolerance)
                    bool elevatorNearTarget = Mathf.Abs(currentElevHeight - targetBargeElevHeight) <= 1f;
    
                    if (elevatorNearTarget)
                    {
                        // Elevator is at height, set full setpoint including arm
                        SetSetpoint(targetBargeSetpoint);
                    }
                    else
                    {
                        // Elevator not at height yet, only move elevator and keep arm at current position
                        _elevatorTargetHeight = targetBargeSetpoint.elevatorHeight;
                        _intakeTargetAngle = targetBargeSetpoint.intakeAngle;
                        // _armTargetAngle stays at current value
                    }

                    break;
                case ReefscapeSetpoints.RobotSpecial:
                    SetSetpoint(L1High);
                    // Otherwise do nothing, stay at current setpoint
                    break;
                case ReefscapeSetpoints.Climb:
                    SetSetpoint(stow);
                    break;
                case ReefscapeSetpoints.Processor:
                    SetSetpoint(processor);
                    break;
                default:
                    throw new ArgumentOutOfRangeException();
            }

            OPIntakeSequence();
            
            SetSetpoints();


        }

        // Spins eEWheels at `speed` and eERollersReverse at the opposite speed,
        // so the reverse set always turns the other way (useful to center a piece
        // instead of pushing it to one side when both wheel sets grip it).
        private void SpinEERollers(float speed)
        {
            foreach (var wheel in eEWheels)
                wheel.VelocityRoller(speed).useAxis(JointAxis.X);
            foreach (var wheel in eERollersReverse)
                wheel.VelocityRoller(-speed).useAxis(JointAxis.X);
        }

        private IEnumerator PlaceCoral()
        {
            _isPlacingCoral = true;

            switch (LastSetpoint)
            {
                case ReefscapeSetpoints.L4:
                    SetSetpoint(L4Place);
                    yield return new WaitForSeconds(0.1f);
                    yield return new WaitUntil(()=> _coralController.ReleaseGamePieceWithForce(new Vector3(0, 0, 0)));

                    break;
                case ReefscapeSetpoints.L3:
                    SetSetpoint(L3Place);
                    yield return new WaitUntil(()=> _coralController.ReleaseGamePieceWithForce(new Vector3(0,0.5f, 2.5f)));

                    break;
                case ReefscapeSetpoints.L2:
                    SetSetpoint(L2Place);
                    yield return new WaitUntil(()=> _coralController.ReleaseGamePieceWithForce(new Vector3(0, 0.5f, 2.5f)));

                    break;
            }
            
            // yield return new WaitForSeconds(0.1f);
            if (LastSetpoint == ReefscapeSetpoints.L1 || LastSetpoint == ReefscapeSetpoints.RobotSpecial)
            {
                // L1 and RobotSpecial use sideways release
                yield return new WaitUntil(()=> _coralController.ReleaseGamePieceWithForce(new Vector3(0, -1.5f, 0)));

            }
        }
        
        private bool ComputeAlignFlip()
        {
            var flip = false;
            if (GetActiveCamera().Value.transform.eulerAngles.y < 180) flip = !flip;
            if (Mathf.Abs(transform.position.x) > 4.489323f && PlayerPrefs.GetInt("PerspectiveAutoAlign", 1) == 1) flip = !flip;
            if (transform.position.x > 0) flip = !flip;
            return flip;
        }

        private void CheckFacingBarge()
        {
            var toZAxisXY = new Vector3(-transform.position.x, -transform.position.y, 0f).normalized;
            var forwardXY = new Vector3(transform.forward.x, transform.forward.y, 0f).normalized;
            var dot = Vector3.Dot(forwardXY, toZAxisXY);
            _facingBarge = dot > 0.0f;
        }
        
        private void OPIntakeSequence()
        {
            if (!IntakeAction.IsPressed())
            {
                _intakeSequenceRunning = false;
                if (!_coralController.HasPiece())
                {
                    _disruptable = true;
                    // Reset placing flag when intake is released and no coral
                    if (_isPlacingCoral)
                    {
                        _isPlacingCoral = false;
                    }
                }
            }

            if (CurrentRobotMode == ReefscapeRobotMode.Coral ||
                (_algaeController.HasPiece() && CurrentRobotMode == ReefscapeRobotMode.Algae))
            {
                if (CurrentSetpoint != ReefscapeSetpoints.HighAlgae && CurrentSetpoint != ReefscapeSetpoints.LowAlgae &&
                    CurrentSetpoint != ReefscapeSetpoints.Barge && CurrentSetpoint != ReefscapeSetpoints.Place /*&&!
                        algaeController.HasPiece()*/)
                {
                    bool hasAlgea = _algaeController.HasPiece();
                    _coralController.RequestIntake(coralIntake, IntakeAction.IsPressed());
                    
                    if (IntakeAction.IsPressed() ||
                        (_coralController.HasPiece() && _coralController.currentStateNum != coralArmStowState.stateNum))
                    {
                        _disruptable = false;
                        _intakeSequenceRunning = true;

                        _armTargetAngle = hasAlgea ? _armTargetAngle : groundCoral.armAngle;
                        _elevatorTargetHeight = hasAlgea ? _elevatorTargetHeight : coralStow.elevatorHeight;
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
                        
                        bool atChasisStow = _coralController.currentStateNum == coralChassisStowState.stateNum &&
                                            _coralController.atTarget;
                        if (atChasisStow)
                        {
                            _armTargetAngle = hasAlgea ? _armTargetAngle : coralStow.armAngle;
                            _intakeTargetAngle = coralStow.intakeAngle;  // ← Add this line

                            if (Utils.WithinAngularRange(arm.GetSingleAxisAngle(JointAxis.X), coralStow.armAngle, 5))
                            {
                                _elevatorTargetHeight = hasAlgea ? _elevatorTargetHeight : groundCoral.elevatorHeight;
                                SpinEERollers(eEWheelSpeed);

                            }
                            else
                            {
                                _elevatorTargetHeight = hasAlgea ? _elevatorTargetHeight : coralStow.elevatorHeight;
                            }

                            _disruptable = true;
                            

                            // Check if elevator is at handoff height
                            float elev = elevator.GetElevatorHeight();
                            bool elevatorAtCoralGrab = Mathf.Abs(elev - groundCoral.elevatorHeight) <= 1f;

                            // Only complete handoff when arm is at stow AND elevator is at handoff height
                            if (elevatorAtCoralGrab && _coralController.atTarget &&
                                Mathf.Approximately(_elevatorTargetHeight, groundCoral.elevatorHeight) && 
                                Utils.WithinAngularRange(arm.GetSingleAxisAngle(JointAxis.X), coralStow.armAngle, 3f))
                            {
                                _coralController.SetTargetState(coralArmStowState);
                            }
                        }
                        bool atArmStow = _coralController.atTarget && _coralController.currentStateNum == coralArmStowState.stateNum;
                        if (atArmStow)
                        {
                            SetState(ReefscapeSetpoints.Stow);
                            _intakeSequenceRunning = false;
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

        private void UpdateIntakeAudio()
        {
            if (BaseGameManager.Instance.RobotState == RobotState.Disabled)
            {
                if (rollerSource.isPlaying || algaeStallSource.isPlaying)
                {
                    rollerSource.Stop();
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
            if (_algaeController.HasPiece() && !algaeStallSource.isPlaying)
            {
                algaeStallSource.Play();
            }
            else if (!_algaeController.HasPiece() && algaeStallSource.isPlaying)
            {
                algaeStallSource.Stop();
            }
        }
        private void UpdateArmPivotAudio()
        {
            var currentPivotAngle = Utils.FlipAngle(arm.GetSingleAxisAngle(JointAxis.X));
            var rawSpeed = Mathf.Abs(currentPivotAngle - _previousArmAngle) / Time.fixedDeltaTime;
            _previousArmAngle = currentPivotAngle;

            _smoothedArmSpeed = Mathf.Lerp(_smoothedArmSpeed, rawSpeed, 1f - speedSmoothing);

            var t = Mathf.InverseLerp(armAudioMinSpeed, armAudioMaxSpeed, _smoothedArmSpeed);

            armSource.pitch = Mathf.Lerp(pitchRange.x, pitchRange.y, t);
            armSource.volume = Mathf.Lerp(volumeRange.x, volumeRange.y, t);

            if (BaseGameManager.Instance.RobotState == RobotState.Disabled)
            {
                if (armSource.isPlaying)
                {
                    armSource.Stop();
                }

                return;
            }
            
            if (Mathf.Abs(_smoothedArmSpeed) > armAudioMinSpeed)
            {
                if (!armSource.isPlaying)
                {
                    armSource.Play();
                }
            }
            else if (armSource.isPlaying)
            {
                armSource.Stop();
            }
        }
            
        private void SetSetpoint(LambotOffseasonSetpoint setpoint)
        {
            _armTargetAngle = setpoint.armAngle;
            _elevatorTargetHeight = setpoint.elevatorHeight;
            _intakeTargetAngle = setpoint.intakeAngle;
        }
        
        private void SetSetpoints()
        {

            arm.SetTargetAngle(_armTargetAngle).withAxis(JointAxis.X).noWrap(noWrapAngle);
            
            elevator.SetTarget(_elevatorTargetHeight);

            groundIntake.SetTargetAngle(_intakeTargetAngle).withAxis(JointAxis.X).noWrap(135f);
        }
    }
}