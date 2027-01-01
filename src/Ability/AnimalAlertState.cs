namespace Prosequor.Ability;

/// <summary>Per-animal alert meter runtime fields (server RAM only).</summary>
public sealed class AnimalAlertState
{
    public float Alert;
    public float CurrentThreat;
    public bool Awake;
    public bool Committed;
    public long AlertTargetEntityId;
    public float AlertTargetThreat;
    public bool PropagatedHerd;
    public float CharacteristicRange = 30f;
    public float TamingGenerations = 10f;
    public float InstaFleeOnDamageChance;
    public float HerdNotifyRange = 12f;
    public bool SensesPlayers;

    /// <summary>
    /// Vanilla AI kept (ungated attacks exist but all have maxGeneration).
    /// Tracked only so nearby players still earn acclimation while the animal is calm.
    /// </summary>
    public bool AcclimatesOnly;
    public bool WasCommitted;
    public long LastIntegrateMs;

    /// <summary>Emotion codes that gate player-targeting seek or melee tasks on this animal.</summary>
    public string[]? AggressionEmotions;

    /// <summary>Last sampled instantaneous threat (flee rolls only on a rise).</summary>
    public float LastThreatSample;

    /// <summary>Last movement band of the alert target (rolls on posture change).</summary>
    public int LastMovementBand = AnimalAlertMath.BandStill;

    public int LastSyncedAlert = -1;
    public int LastSyncedThreat = -1;
    public int LastSyncedFlags = -1;
    public long LastSyncedTarget = -1;
}
