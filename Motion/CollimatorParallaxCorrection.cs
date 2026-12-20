using System;
using Comfort.Common;
using EFT;
using EFT.Animations;
using UnityEngine;

namespace Aero.FPTweak.Motion
{
    // Makes every collimator dot parallax-free. The CW FX/Collimator shader puts the dot centre at lens-object point
    // k*c (k = _MarkScale, c = the rendering camera's position in lens object space), so a sight with k != 1 shows
    // parallax. Per camera, before culling, _MarkShift is offset on the active sight's renderer through a property
    // block so the dot behaves as if k were 1 (size kept).
    internal static class CollimatorParallaxCorrection
    {
        static bool _enabled;
        static bool _exLogged;
        static MeshRenderer _last;
        static Material _lastMat;
        static bool _logged;
        static bool _lastOn;
        static float _lastK;
        static string _lastName;
        static readonly MaterialPropertyBlock _block = new MaterialPropertyBlock();

        // The active sight and its mark scale are the same for every camera of a frame, so they are looked up once
        // per frame; the camera-dependent shift is still computed per camera.
        struct Active
        {
            public CollimatorSight Sight;
            public float K;
        }

        static readonly FrameCache<Active> _active = new FrameCache<Active>(FindActive);

        public static void Enable()
        {
            if (_enabled) return;
            _enabled = true;
            Camera.onPreCull += OnPreCull;
        }

        static void LogChange(bool on, string name, float k)
        {
            if (_logged && on == _lastOn && name == _lastName && Mathf.Abs(k - _lastK) < 1e-4f) return;
            _logged = true;
            _lastOn = on;
            _lastName = name;
            _lastK = k;
            if (DeveloperHooks.RoutineLog) PluginLog.Logger?.LogInfo($"[CollimatorParallax] correction {(on ? "on" : "off")} for {name} (k {k:F3})");
        }

        static void Release()
        {
            var prev = _last;
            var mat = _lastMat;
            _last = null;
            _lastMat = null;
            if (prev == null || mat == null) return;
            prev.GetPropertyBlock(_block);
            _block.SetVector("_MarkShift", mat.GetVector("_MarkShift"));
            prev.SetPropertyBlock(_block);
        }

        static void OnPreCull(Camera cam)
        {
            try
            {
                Active active = _active.Get(Time.frameCount);
                CollimatorSight col = active.Sight;
                float k = active.K;
                if (col == null)
                {
                    if (_last != null || _lastOn) LogChange(false, _lastName ?? "", _lastK);
                    Release();
                    return;
                }

                var rend = col.CollimatorMeshRenderer;
                var mat = col.CollimatorMaterial;
                if (_last != rend) Release();

                Vector3 c = rend.transform.worldToLocalMatrix.MultiplyPoint3x4(cam.transform.position);
                Vector4 m = mat.GetVector("_MarkShift");
                float f = 1f - 1f / k;
                m.x += c.x * f;
                m.z += c.z * f;

                rend.GetPropertyBlock(_block);
                _block.SetVector("_MarkShift", m);
                rend.SetPropertyBlock(_block);
                _last = rend;
                _lastMat = mat;
                LogChange(true, rend.gameObject.name, k);
            }
            catch (Exception e)
            {
                if (_exLogged) return;
                _exLogged = true;
                PluginLog.Logger?.LogWarning($"[CollimatorParallax] {e}");
            }
        }

        static Active FindActive()
        {
            CollimatorSight sight = FindActiveSight(out float k);
            return new Active { Sight = sight, K = k };
        }

        static CollimatorSight FindActiveSight(out float k)
        {
            k = 1f;
            Player player = Singleton<GameWorld>.Instance?.MainPlayer;
            if (player == null) return null;
            var pwa = player.ProceduralWeaponAnimation;
            if (pwa == null) return null;
            if (!(player.HandsController is Player.FirearmController)) return null;
            if (player.PointOfView != EPointOfView.FirstPerson) return null;

            var list = pwa.ScopeAimTransforms;
            if (list == null || list.Count <= 0) return null;
            var idx = pwa.AimIndex;
            if (idx < 0) return null;
            var sight = list[idx % list.Count];
            var cache = sight?.ScopePrefabCache;
            if (cache == null) return null;
            var id = cache.CurrentModeId;
            if (id < 0 || id >= cache.ModesCount) return null;
            var info = cache.GetScopeModeInfo(id);
            var col = info?.CollimatorSight;
            if (col == null || col.CollimatorMeshRenderer == null || col.CollimatorMaterial == null || !col.isActiveAndEnabled) return null;
            k = col.CollimatorMaterial.GetFloat("_MarkScale");
            if (Mathf.Abs(k - 1f) < 1e-4f) return null;
            return col;
        }
    }
}
