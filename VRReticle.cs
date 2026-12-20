using UnityEngine;
using UnityEngine.Rendering;

namespace ValheimVR
{
    /// <summary>
    /// World-space aiming reticle for bows and other ranged weapons: a ring where your shot is pointed
    /// (straight line, so arrows drop a little below it at long range). It fills in as you draw the bow.
    /// Valheim's own centre crosshair is hidden while it's shown.
    /// </summary>
    internal static class VRReticle
    {
        static Transform ring;
        static Material mat;
        static bool hidHudCrosshair;
        static readonly RaycastHit[] hits = new RaycastHit[16];

        public static void Update(Player p, VRManager vr, bool uiMode)
        {
            bool show = Plugin.AimReticle.Value && p != null && !uiMode && Ranged(p) && vr.AimHand.gameObject.activeInHierarchy;
            if (!show) { Hide(); return; }
            if (ring == null) Build();

            Vector3 origin, dir;
            if (VRBow.Drawing) { origin = vr.RightHand.position; dir = VRBow.AimDirection; }
            else { origin = vr.AimHand.position; dir = vr.AimHand.forward; }

            float dist = 60f;
            int n = Physics.RaycastNonAlloc(origin, dir, hits, 100f, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                if (hits[i].collider == null || hits[i].distance < 0.3f) continue;
                if (hits[i].collider.GetComponentInParent<Player>() == p) continue;
                if (hits[i].distance < dist) dist = hits[i].distance;
            }

            Vector3 point = origin + dir * dist;
            ring.gameObject.SetActive(true);
            ring.position = point;
            ring.rotation = Quaternion.LookRotation(point - vr.Head.position);
            float size = Vector3.Distance(vr.Head.position, point) * 0.025f;   // constant angular size
            ring.localScale = new Vector3(size, size, size);
            float draw = VRBow.Drawing ? VRBow.DrawPercentage : 0f;
            var c = Color.Lerp(Color.white, new Color(0.4f, 1f, 0.4f), draw);
            c.a = Mathf.Clamp01(Plugin.AimReticleOpacity.Value * Mathf.Lerp(0.8f, 1.2f, draw));
            mat.color = c;

            // Valheim's crosshair sits at the centre of the (head-following) HUD panel, which is meaningless while aiming by hand.
            var hud = Hud.instance;
            if (hud != null)
            {
                if (hud.m_crosshair != null) hud.m_crosshair.enabled = false;
                if (hud.m_crosshairBow != null) hud.m_crosshairBow.enabled = false;
                hidHudCrosshair = true;
            }
        }

        static bool Ranged(Player p)
        {
            if (VRWeapons.BowInLeftHand || VRWeapons.SpearThrowGrip) return true;
            var w = p.GetCurrentWeapon();
            return w != null && w.m_shared != null && w.m_shared.m_attack != null &&
                   w.m_shared.m_attack.m_attackType == Attack.AttackType.Projectile;
        }

        public static void Hide()
        {
            if (ring != null && ring.gameObject.activeSelf) ring.gameObject.SetActive(false);
            if (hidHudCrosshair && Hud.instance != null)
            {
                if (Hud.instance.m_crosshair != null) Hud.instance.m_crosshair.enabled = true;
                if (Hud.instance.m_crosshairBow != null) Hud.instance.m_crosshairBow.enabled = true;
            }
            hidHudCrosshair = false;
        }

        static void Build()
        {
            const int Seg = 32;
            var verts = new Vector3[Seg * 2];
            var tris = new int[Seg * 6];
            for (int i = 0; i < Seg; i++)
            {
                float a = i * Mathf.PI * 2f / Seg;
                var d = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
                verts[i] = d * 0.35f; verts[i + Seg] = d * 0.5f;
                int nx = (i + 1) % Seg, t = i * 6;
                tris[t] = i; tris[t + 1] = i + Seg; tris[t + 2] = nx;
                tris[t + 3] = nx; tris[t + 4] = i + Seg; tris[t + 5] = nx + Seg;
            }
            var mesh = new Mesh { vertices = verts, triangles = tris };
            var cols = new Color[verts.Length]; for (int i = 0; i < cols.Length; i++) cols[i] = Color.white;
            mesh.colors = cols;
            mesh.RecalculateBounds();

            var go = new GameObject("VRReticle");
            Object.DontDestroyOnLoad(go);
            ring = go.transform;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            mat = new Material(Shader.Find("UI/Default"));
            mat.SetInt("unity_GUIZTestMode", (int)CompareFunction.Always);
            mat.renderQueue = 4100;
            r.sharedMaterial = mat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            go.SetActive(false);
        }
    }
}
