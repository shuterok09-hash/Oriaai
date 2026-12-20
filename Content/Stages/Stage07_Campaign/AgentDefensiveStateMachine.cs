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
        public bool IsDefending { get; private set; }
        public bool EnteredDefensiveState { get; private set; }
        public bool HoldPosition { get; private set; }
        public bool SuppressJump { get; private set; }
        public bool SuspendTraversalActions { get; private set; }

        internal AgentDefensiveDecision(
            AgentDefensiveState state,
            int direction,
            bool enteredDefensiveState,
            bool holdPosition)
        {
            State = state;
            Direction = direction;
            IsDefending = state != AgentDefensiveState.Exploring;
            EnteredDefensiveState = enteredDefensiveState;
            HoldPosition = holdPosition;
            SuppressJump = IsDefending;
            SuspendTraversalActions = IsDefending;
        }
    }

    /// <summary>
    /// Small deterministic state machine that decides when to evade, retreat,
    /// hold, and resume ordinary exploration. Lane safety is measured by the
    /// navigation layer and supplied as input.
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
            bool rightLaneSafe)
        {
            int current = NormalizeDirection(currentDirection);
            int preferred = NormalizeDirection(
                preferredDirection == 0 ? current : preferredDirection);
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
                    if (retreatDirection == 0)
                    {
                        SetState(AgentDefensiveState.Holding);
                        _evadeTicksRemaining = HoldCommitTicks;
                    }
                    else
                    {
                        _lockedDirection = retreatDirection;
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
                if (evadeDirection == 0)
                {
                    SetState(AgentDefensiveState.Holding);
                    _evadeTicksRemaining = HoldCommitTicks;
                }
                else
                {
                    _lockedDirection = evadeDirection;
                    if (State == AgentDefensiveState.Exploring ||
                        State == AgentDefensiveState.Recovering)
                    {
                        SetState(AgentDefensiveState.ThreatDetected);
                        _evadeTicksRemaining = 1;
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

            if (defending)
            {
                int desired = hasNearbyThreat
                    ? preferred
                    : (_lockedDirection == 0 ? current : _lockedDirection);
                outputDirection = SelectSafeDirection(
                    desired, leftLaneSafe, rightLaneSafe);

                if (outputDirection == 0)
                {
                    holdPosition = true;
                    if (State != AgentDefensiveState.Holding)
                        SetState(AgentDefensiveState.Holding);
                    _evadeTicksRemaining = State == AgentDefensiveState.Retreating
                        ? _evadeTicksRemaining
                        : HoldCommitTicks;
                }
                else
                {
                    _lockedDirection = outputDirection;
                }
            }

            bool enteredDefensiveState =
                (previousState == AgentDefensiveState.Exploring ||
                 previousState == AgentDefensiveState.Recovering) &&
                State != AgentDefensiveState.Exploring &&
                State != AgentDefensiveState.Recovering;

            return new AgentDefensiveDecision(
                State, outputDirection, enteredDefensiveState, holdPosition);
        }

        public void ForceHolding()
        {
            SetState(AgentDefensiveState.Holding);
            _evadeTicksRemaining = HoldCommitTicks;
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

        private void SetState(AgentDefensiveState state)
        {
            State = state;
        }
    }
}
