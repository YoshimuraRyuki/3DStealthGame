using UnityEngine;

public partial class WebSocketClient
{
    public void ApplyFallTeleport(string id, Vector3 position, Quaternion rotation)
    {
        if (!playerObjects.TryGetValue(id, out var actor) || actor == null) return;
        var player = actor.GetComponent<PlayerController>();
        if (player != null) { player.BeginStagger(); player.isAction = false; player.lastTrigger = ""; }
        var body = actor.GetComponent<Rigidbody>();
        if (body != null)
        {
            if (!body.isKinematic) { body.velocity = Vector3.zero; body.angularVelocity = Vector3.zero; }
            body.position = position; body.rotation = rotation;
        }
        actor.transform.SetPositionAndRotation(position, rotation);
        // Update interpolation targets as well, rather than changing Transform alone.
        targetPositions[id] = position; targetRotations[id] = rotation;
    }
}
