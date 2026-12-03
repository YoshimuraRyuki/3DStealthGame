using UnityEngine;

public sealed partial class CoopGameSession
{
    private bool introStarted, introHostReady, introGuestReady, introRemoteActive;
    private float nextIntroRequest;
    public bool IntroPaused => !introStarted && (CoopIntroTutorial.Active != null || introRemoteActive);
    public bool IntroHostReady => introHostReady;
    public bool IntroGuestReady => introGuestReady;
    public bool IntroLocalReady => IsHost ? introHostReady : introGuestReady;
    public bool IntroCanConfirm => Ready && network != null && network.CoopPlayer(network.myId) != null;

    private void TickIntro()
    {
        if (!IsHost || !IntroPaused || !IntroCanConfirm) return;
        var ui = CoopIntroTutorial.Active;
        bool guestExists = false;
        foreach (var pair in network.CoopPlayers)
            if (pair.Key != network.myId && pair.Value != null) guestExists = true;
        if (introHostReady && ((guestExists && introGuestReady) || (ui != null && ui.AllowSoloDebug && !guestExists)))
        {
            introStarted = true;
            nextSnapshot = 0f;
            if (ui != null) ui.RefreshPause();
        }
    }
    public void SetIntroReady(bool ready)
    {
        if (!IntroPaused || !IntroCanConfirm) return;
        if (IsHost) { introHostReady = ready; nextSnapshot = 0f; TickIntro(); }
        else
        {
            // Retry on unscaled time until the authoritative snapshot acknowledges it.
            nextIntroRequest = Time.unscaledTime + 0.5f;
            network.SendCoop(new CoopRequest { session_id = network.CoopSessionId,
                op = "intro_ready", intro_ready = ready });
        }
    }
    public void RetryIntroReady(bool ready)
    {
        if (!IsHost && IntroPaused && IntroCanConfirm && Time.unscaledTime >= nextIntroRequest)
            SetIntroReady(ready);
    }
    private void ReceiveIntroReady(CoopRequest request)
    {
        if (!IsHost || !IntroPaused || network == null || request.session_id != network.CoopSessionId ||
            string.IsNullOrEmpty(request.sender_id) || request.sender_id == network.myId ||
            network.CoopPlayer(request.sender_id) == null) return;
        introGuestReady = request.intro_ready;
        nextSnapshot = 0f; TickIntro();
    }
    private CoopIntroState CaptureIntroState()
    {
        return new CoopIntroState { active = CoopIntroTutorial.Active != null,
            started = introStarted, host_ready = introHostReady, guest_ready = introGuestReady };
    }
    private void ApplyIntroState(int protocol, CoopIntroState state)
    {
        if (IsHost || protocol != 1 || state == null) return;
        introRemoteActive = state.active;
        introHostReady = state.host_ready; introGuestReady = state.guest_ready;
        // Started never rolls back within the same CoopGameSession.
        introStarted |= state.started || !state.active;
        var ui = CoopIntroTutorial.Active;
        if (ui != null) ui.RefreshPause();
    }
}
