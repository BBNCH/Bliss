using System;
using System.Collections.Generic;
using Bliss.Core;
using Bliss.Game;
using Bliss.Menu;
using EFT;
using EFT.Ballistics;
using UnityEngine;

namespace Bliss.Features.Fun
{
    [Phase(9)]
    public sealed class RagdollFeature : Feature
    {
        public sealed class Config
        {
            public bool Enabled;
            public KeyCode Key = KeyCode.None;
            public bool EveryDeath;
            public float Force = 18f;
            public float Lift = 45f;
            public float Spin = 30f;
        }

        private static readonly Config _cfg = new Config();
        public override string Id => "ragdoll";
        public override object Settings => _cfg;
        public override string MenuCard => "Fun";
        public override int MenuOrder => 30;

        private sealed class Pending { public Player Victim; public Vector3 Dir; public float Until; }
        private static readonly List<Pending> _pending = new List<Pending>();
        private static readonly List<Rigidbody> _bodies = new List<Rigidbody>();

        public override void Init()
        {
            Player.OnPlayerDeadStatic += OnDeath;
        }

        private static void OnDeath(Player victim, IPlayer killer, DamageInfo info, EBodyPart part)
        {
            try
            {
                if (!_cfg.Enabled || !GameState.InRaid || GameState.Panic || victim == null) return;
                var me = GameState.Local;
                if (victim == me) return;
                bool mine = me != null && killer != null && killer.ProfileId == me.ProfileId;
                if (!mine && !_cfg.EveryDeath) return;

                Vector3 dir = info.Direction;
                if (dir.sqrMagnitude < 1e-4f && killer != null) dir = victim.Position - killer.Position;
                dir.y = Mathf.Max(dir.y, 0f);
                if (dir.sqrMagnitude < 1e-4f) dir = victim.Transform.forward * -1f;
                _pending.Add(new Pending { Victim = victim, Dir = dir.normalized, Until = Time.unscaledTime + 2f });
            }
            catch (Exception ex) { Log.ErrorOnce("ragdoll.death", ex); }
        }

        public override void Update()
        {
            if (Hotkey.Down(_cfg.Key))
            {
                _cfg.Enabled = !_cfg.Enabled;
                MenuSystem.MarkDirty();
                MenuSystem.Toast(_cfg.Enabled ? "Ragdoll launch on" : "Ragdoll launch off");
            }
            if (_pending.Count == 0) return;
            if (!GameState.InRaid) { _pending.Clear(); return; }

            float now = Time.unscaledTime;
            for (int i = _pending.Count - 1; i >= 0; i--)
            {
                var p = _pending[i];
                bool done = p.Victim == null || now > p.Until;
                try { if (!done) done = Launch(p); }
                catch (Exception ex) { Log.ErrorOnce("ragdoll.launch", ex); done = true; }
                if (done) _pending.RemoveAt(i);
            }
        }

        private static bool Launch(Pending p)
        {
            _bodies.Clear();
            p.Victim.GetComponentsInChildren(false, _bodies);
            int moving = 0;
            foreach (var rb in _bodies) if (rb != null && !rb.isKinematic) moving++;
            if (moving < 5) return false;

            float force = Mathf.Max(0f, _cfg.Force);
            Vector3 v = p.Dir * force + Vector3.up * force * (_cfg.Lift / 100f);
            Vector3 spin = UnityEngine.Random.onUnitSphere * force * 0.4f * (_cfg.Spin / 100f);
            foreach (var rb in _bodies)
            {
                if (rb == null || rb.isKinematic) continue;
                rb.WakeUp();
                rb.AddForce(v + UnityEngine.Random.insideUnitSphere * force * 0.08f, ForceMode.VelocityChange);
                rb.AddTorque(spin, ForceMode.VelocityChange);
            }
            return true;
        }

        public override void ListActive(List<string> into) { if (_cfg.Enabled) into.Add("ragdoll launch"); }

        public override void DrawMenu(Ui ui)
        {
            ui.Separator();
            ui.Tip("Bodies go flying when they die");
            ui.Toggle("Ragdoll launch", ref _cfg.Enabled, ref _cfg.Key);
            ui.Tip("Off: only your kills");
            ui.Toggle("Launch on every death", ref _cfg.EveryDeath);
            ui.Slider("Launch force", ref _cfg.Force, 2f, 80f, 0, " m/s");
            ui.Tip("How much of the force goes upward");
            ui.Slider("Lift", ref _cfg.Lift, 0f, 200f, 0, "%");
            ui.Slider("Spin", ref _cfg.Spin, 0f, 100f, 0, "%");
        }
    }
}
