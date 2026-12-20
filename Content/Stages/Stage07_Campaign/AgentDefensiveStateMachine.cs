namespace OriaAI.Content.Stages.Stage07_Campaign
{
    /// <summary>
    /// Explicit defensive states for the agent's movement policy. This controller
    /// is deliberately independent of NPC attack and item-use behavior.
    /// </summary>
    public enum AgentDefensiveState
    {
        Exploring,
        ThreatDetected,
        Evading,
        Retreating,
        Holding,
        Recovering
    }

    public struct AgentDefensiveDecision
    {
        public AgentDefensiveState State { get; private set; }
        public int Direction { get; private set; }
        public int VerticalDirection { get; private set; }
        public bool IsDefending { get; private set; }
        public bool EnteredDefensiveState { get; private set; }
        public bool HoldPosition { get; private set; }
        public bool SuppressJump { get; private set; }
        public bool SuspendTraversalActions { get; private set; }

        internal AgentDefensiveDecision(
            AgentDefensiveState state,
            int direction,
            int verticalDirection,
            bool enteredDefensiveState,
            bool holdPosition)
        {
            State = state;
            Direction = direction;
            VerticalDirection = verticalDirection;
            IsDefending = state != AgentDefensiveState.Exploring;
            EnteredDefensiveState = enteredDefensiveState;
            HoldPosition = holdPosition;
            SuppressJump = IsDefending;
            SuspendTraversalActions = IsDefending;
        }
    }

    /// <summary>
    /// Deterministic state machine for threat response. The navigation layer
    /// supplies safe horizontal lanes and a verified vertical route (rope climb
    /// or a checked one-way-platform drop); this class only selects a response.
    /// </summary>
    public sealed class AgentDefensiveStateMachine
    {
        public const int RetreatHealthPercent = 35;
        public const int RetreatDurationTicks = 90;
        public const int EvadeCommitTicks = 18;
        public const int HoldCommitTicks = 6;

        private int _retreatTicksRemaining;
        private int _evadeTicksRemaining;
        private int _lockedDirection = 1;
        private int _lockedVerticalDirection;

        public AgentDefensiveState State { get; private set; } =
            AgentDefensiveState.Exploring;

        public bool IsDefending => State != AgentDefensiveState.Exploring;

        public string ActivityLabel
        {
            get
            {
                switch (State)
                {
                    case AgentDefensiveState.ThreatDetected: return "Threat detected";
                    case AgentDefensiveState.Evading: return "Evading";
                    case AgentDefensiveState.Retreating: return "Retreating";
                    case AgentDefensiveState.Holding: return "Holding position";
                    case AgentDefensiveState.Recovering: return "Recovering";
                    default: return "Exploring";
                }
            }
        }

        public AgentDefensiveDecision Update(
            int currentDirection,
            int life,
            int maxLife,
            bool hasNearbyThreat,
            int preferredDirection,
            bool leftLaneSafe,
            bool rightLaneSafe,
            int safeVerticalDirection = 0)
        {
            int current = NormalizeDirection(currentDirection);
            int preferred = NormalizeDirection(
                preferredDirection == 0 ? current : preferredDirection);
            int vertical = NormalizeVerticalDirection(safeVerticalDirection);
            AgentDefensiveState previousState = State;

            bool criticalHealth = life > 0 && maxLife > 0 &&
                (long)life * 100L <= (long)maxLife * RetreatHealthPercent;

            if (hasNearbyThreat && criticalHealth)
                _retreatTicksRemaining = RetreatDurationTicks;

            if (_retreatTicksRemaining > 0)
            {
                if (hasNearbyThreat)
                {
                    int retreatDirection = SelectSafeDirection(
                        preferred, leftLaneSafe, rightLaneSafe);
                    if (retreatDirection == 0 && vertical == 0)
                    {
                        SetState(AgentDefensiveState.Holding);
                        _evadeTicksRemaining = HoldCommitTicks;
                        _lockedVerticalDirection = 0;
                    }
                    else
                    {
                        _lockedDirection = retreatDirection == 0
                            ? current
                            : retreatDirection;
                        _lockedVerticalDirection = retreatDirection == 0 ? vertical : 0;
                        SetState(AgentDefensiveState.Retreating);
                    }
                }
                else
                {
                    _retreatTicksRemaining--;
                    SetState(_retreatTicksRemaining > 0
                        ? AgentDefensiveState.Recovering
                        : AgentDefensiveState.Exploring);
                }
            }
            else if (hasNearbyThreat)
            {
                int evadeDirection = SelectSafeDirection(
                    preferred, leftLaneSafe, rightLaneSafe);
                if (evadeDirection == 0 && vertical == 0)
                {
                    SetState(AgentDefensiveState.Holding);
                    _evadeTicksRemaining = HoldCommitTicks;
                    _lockedVerticalDirection = 0;
                }
                else
                {
                    _lockedDirection = evadeDirection == 0 ? current : evadeDirection;
                    _lockedVerticalDirection = evadeDirection == 0 ? vertical : 0;
                    if (State == AgentDefensiveState.Exploring ||
                        State == AgentDefensiveState.Recovering)
                    {
                        SetState(AgentDefensiveState.ThreatDetected);
                        _evadeTicksRemaining = EvadeCommitTicks;
                    }
                    else
                    {
                        SetState(AgentDefensiveState.Evading);
                        _evadeTicksRemaining = EvadeCommitTicks;
                    }
                }
            }
            else if (_evadeTicksRemaining > 0 && State != AgentDefensiveState.Exploring)
            {
                _evadeTicksRemaining--;
                SetState(_evadeTicksRemaining > 0
                    ? AgentDefensiveState.Recovering
                    : AgentDefensiveState.Exploring);
            }
            else
            {
                SetState(AgentDefensiveState.Exploring);
            }

            bool defending = State != AgentDefensiveState.Exploring;
            bool holdPosition = false;
            int outputDirection = current;
            int outputVerticalDirection = 0;

            if (defending)
            {
                if (hasNearbyThreat)
                {
                    int desiredDirection = SelectSafeDirection(
                        preferred, leftLaneSafe, rightLaneSafe);
                    if (desiredDirection != 0)
                    {
                        outputDirection = desiredDirection;
                        _lockedDirection = desiredDirection;
                        _lockedVerticalDirection = 0;
                    }
                    else if (vertical != 0)
                    {
                        outputVerticalDirection = vertical;
                        _lockedDirection = current;
                        _lockedVerticalDirection = vertical;
                    }
                    else
                    {
                        holdPosition = true;
                        if (State != AgentDefensiveState.Holding)
                            SetState(AgentDefensiveState.Holding);
                        _lockedVerticalDirection = 0;
                    }
                }
                else
                {
                    int lockedDirection = SelectSafeDirection(
                        _lockedDirection, leftLaneSafe, rightLaneSafe);
                    if (lockedDirection != 0)
                    {
                        outputDirection = lockedDirection;
                        _lockedDirection = lockedDirection;
                        _lockedVerticalDirection = 0;
                    }
                    else if (_lockedVerticalDirection != 0 &&
                        vertical == _lockedVerticalDirection)
                    {
                        outputVerticalDirection = _lockedVerticalDirection;
                    }
                    else if (vertical != 0)
                    {
                        outputVerticalDirection = vertical;
                        _lockedVerticalDirection = vertical;
                    }
                    else
                    {
                        holdPosition = true;
                        if (State != AgentDefensiveState.Holding)
                            SetState(AgentDefensiveState.Holding);
                    }
                }
            }

            bool enteredDefensiveState =
                (previousState == AgentDefensiveState.Exploring ||
                 previousState == AgentDefensiveState.Recovering) &&
                State != AgentDefensiveState.Exploring &&
                State != AgentDefensiveState.Recovering;

            return new AgentDefensiveDecision(
                State,
                outputDirection,
                outputVerticalDirection,
                enteredDefensiveState,
                holdPosition);
        }

        public void ForceHolding()
        {
            SetState(AgentDefensiveState.Holding);
            _evadeTicksRemaining = HoldCommitTicks;
            _lockedVerticalDirection = 0;
        }

        private static int SelectSafeDirection(
            int preferredDirection, bool leftLaneSafe, bool rightLaneSafe)
        {
            int preferred = NormalizeDirection(preferredDirection);
            if (preferred < 0 && leftLaneSafe)
                return -1;
            if (preferred > 0 && rightLaneSafe)
                return 1;

            if (preferred < 0 && rightLaneSafe)
                return 1;
            if (preferred > 0 && leftLaneSafe)
                return -1;

            return 0;
        }

        private static int NormalizeDirection(int direction)
        {
            return direction < 0 ? -1 : 1;
        }

        private static int NormalizeVerticalDirection(int direction)
        {
            return direction < 0 ? -1 : (direction > 0 ? 1 : 0);
        }

        private void SetState(AgentDefensiveState state)
        {
            State = state;
        }
    }
}
