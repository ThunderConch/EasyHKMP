using UnityEngine;

namespace EasyHKMP.HybridCoop.Core;

internal sealed class CoopEffects : MonoBehaviour {
    private CloakSoul _soul;
    private SummonLight _light;
    private SoulFlare _invitation;
    private GameObject _link;

    internal void Invite(GameObject from, GameObject to) {
        if (!from || !to || !from.TryGetComponent<Renderer>(out var body)) {
            EndInvite();
            return;
        }
        if (!_link) {
            _link = new GameObject("Soul invitation");
            _invitation = new SoulFlare(_link, body);
        }
        _invitation.Invite(from.transform.position, to.transform.position, Time.time);
    }

    internal void InviteChime() => NativeFx.PlayBeaconChime(urgent: false);
    internal void HopOffSfx() => NativeFx.PlayHopSfx();

    internal void EndInvite() {
        _invitation?.Dispose();
        _invitation = null;
        if (_link) Destroy(_link);
        _link = null;
    }

    internal void Carry(GameObject carrier, GameObject rider, bool animate) {
        EndInvite();
        StopSoul();
        if (!carrier || !rider) return;
        _soul = gameObject.AddComponent<CloakSoul>();
        _soul.Begin(carrier, rider, animate);
    }

    internal void Pressure(float left, bool local) {
        if (_soul) _soul.Pressure(left, local);
    }

    internal void Burst() {
        if (_soul) _soul.Burst();
    }

    internal void ReleaseSoul(Vector2 point) {
        if (_soul) _soul.Release(point);
    }

    internal void StopSoul() {
        if (_soul) _soul.Stop();
        _soul = null;
    }

    private void StartLight(GameObject hero, SummonLight.Stage stage) {
        EndSummon();
        if (!hero || !hero.TryGetComponent<Renderer>(out var body)) return;
        _light = new GameObject("Summon light").AddComponent<SummonLight>();
        _light.Begin(body, stage);
    }

    internal void SummonRing(GameObject hero) => StartLight(hero, SummonLight.Stage.Wait);
    internal void Ascend(GameObject hero) => StartLight(hero, SummonLight.Stage.Rise);

    internal void BossArrival(GameObject hero, bool partner) {
        if (!partner) StartLight(hero, SummonLight.Stage.Fall);
        else if (_light && hero) _light.AddPartner(hero);
    }

    internal void EndSummon() {
        if (_light) _light.Stop();
        _light = null;
    }

    private void OnDestroy() {
        EndInvite();
        StopSoul();
        EndSummon();
    }
}
