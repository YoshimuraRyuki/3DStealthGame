using System;
using UnityEngine;

public enum AttackElement { Fire = 0, Water = 1 }

[Serializable] public sealed class CoopRequest
{
    public string type = "coop_request", session_id, sender_id, op, target;
    public Vector3 direction;
    public bool native_core;
    public bool intro_ready;
    public int transport_sequence, transport_epoch;
}
[Serializable] public sealed class CoopShot
{
    public string type = "coop_shot", session_id, owner;
    public Vector3 origin, direction;
    public int element, damage;
    public float speed, range, radius;
}
[Serializable] public sealed class CoopState
{
    public string type = "coop_state", session_id;
    public int sequence;
    [NonSerialized] public double local_received_at; // 計測専用。通信には含めない。
    public bool cleared;
    public int delivery_protocol, delivered_cores, total_cores;
    public float elapsed;
    public int native_core_protocol;
    public NativeCoreState[] native_cores;
    public int transport_protocol;
    public CoopTransportPlayerState[] transport_players;
    public int thread_protocol;
    public CoopThreadState thread;
    public CoopThreadEnemyState[] thread_enemies;
    public bool thread_critical;
    public CoopFallResetState fall_reset;
    public int intro_protocol;
    public CoopIntroState intro;
    public CoopImpact[] impacts;
    public CoopCoreState[] cores;
    public CoopPlayerState[] players;
    public CoopGimmickState[] gimmicks;
    public CoopAttackConditionState[] attackConditions;
}
[Serializable] public sealed class CoopCoreState
{
    public string key, owner = "", enemy = "";
    public int mode; // 0: ground, 1: player, 2: reserved, 3: returned
    public Vector3 position;
}
[Serializable] public sealed class CoopPlayerState
{
    public string id;
    public float stun, immune;
}
[Serializable] public sealed class CoopGimmickState { public string key; public bool activated; }

[Serializable] public sealed class CoopAttackConditionState
{
    public string key;
    public bool allowed, requireElement;
    public int element;
}

// Cosmetic events only: kind 0=surface, 1=confirmed damage, 2=blocked.
[Serializable] public sealed class CoopImpact
{
    public int id, element, kind;
    public Vector3 position, normal;
    [NonSerialized] public float expiresAt;
}

[Serializable] public sealed class NativeCoreState
{
    public string key, owner = "", enemy = "";
    public int mode; // 0: ground, 1: player, 2: enemy
    public bool active;
    public bool has_velocity;
    public bool has_sample_time;
    public float sample_time;
    public Vector3 velocity;
    public Vector3 position;
    public Quaternion rotation;
}

[Serializable] public sealed class CoopFallResetState
{
    public int revision;
    public CoopFallPlayerSpawn[] players;
    public CoopFallCoreSpawn[] cores;
}
[Serializable] public sealed class CoopFallPlayerSpawn
{
    public string id;
    public Vector3 position;
    public Quaternion rotation;
}
[Serializable] public sealed class CoopFallCoreSpawn
{
    public string key;
    public Vector3 position;
    public Quaternion rotation;
}

[Serializable] public sealed class CoopThreadState
{
    public bool valid;
    public int revision;
    public Vector3[] points;
}
[Serializable] public sealed class CoopThreadEnemyState
{
    public string key;
    public Vector3 position;
    public Quaternion rotation;
    public int health, max_health;
    public bool active;
}

[Serializable] public sealed class CoopIntroState
{
    public bool active, started, host_ready, guest_ready;
}

[Serializable] public sealed class CoopTransportPlayerState
{
    public string id;
    public Vector3 position, velocity;
    public Quaternion rotation;
    public int input_ack;
    public int input_diag_protocol, applied_input_ack;
    public float input_host_wait_ms, input_publish_wait_ms;
}
