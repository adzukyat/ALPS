using System.Collections.Generic;
using UnityEngine;
using AdzukiSoft.ALPS.Vrsl;

namespace AdzukiSoft.ALPS
{
    /// <summary>Drives a VR Stage Lighting DMX Static fixture.</summary>
    [AddComponentMenu("ALPS/ALPS VRSL Fixture")]
    public class AlpsVRSLFixture : AlpsFixture
    {
        [Tooltip("The VRSL fixture to drive. Found in children when left empty.")]
        public VRStageLighting_DMX_Static target;

        /// <summary>The renderers <see cref="SetPreviewProjection"/> hides, found when the preview first captures the fixture.</summary>
        private readonly List<Renderer> _projection = new List<Renderer>();
        private bool _captured;

        public override int AdapterKind => AlpsShowPlayer.AdapterVRSLDmxStatic;

        public override bool IsReady => ResolveTarget() != null;

        public override bool IsLaser => AlpsShowPlayer.GetVRSLLaserMaterial(ResolveTarget()) != null;

        public override Transform AimTransform =>AlpsShowPlayer.GetVRSLAimTransform(ResolveTarget());

        /// <summary>
        /// A multi light bar reads a dimmer and a colour per segment over four rows of the
        /// grid, which this one fixture on one row does not write.
        /// </summary>
        public override string SetupWarning => AlpsVRSLMultiLightBar.IsMultiLightBar(ResolveTarget())
            ? $"'{name}' is a multi light bar, which a show drives segment by segment. Replace its ALPS VRSL Fixture with an ALPS VRSL Multi Light Bar."
            : null;

        public VRStageLighting_DMX_Static ResolveTarget()
        {
            if (target == null)
            {
                target = GetComponentInChildren<VRStageLighting_DMX_Static>(true);
            }

            return target;
        }

        public override void CaptureDefault(float[] frame, int offset)
        {
            var fixture = ResolveTarget();
            if (fixture == null)
            {
                AlpsShowPlayer.WriteNeutralFrame(frame, offset);
                return;
            }

            AlpsShowPlayer.CaptureVRSL(fixture, frame, offset);
            _captured = true;
            _projection.Clear();
            CollectProjectionRenderers(_projection);
        }

        public override void RestoreAuthored(float[] frame, int offset)
        {
            var fixture = ResolveTarget();
            if (fixture == null || !_captured)
            {
                return;
            }

            // The preview put the fixture's property block in DMX mode.
            AlpsVrslAuthoredState.RestorePreview(fixture);
            SetPreviewProjection(true);
        }

        /// <summary>
        /// The fixture's renderers drawn with one of VRSL's projection shaders, which the gobo's
        /// projection switch hides. A mirror ball's light is not one of them: the ball has no
        /// gobo, and its light is all it throws, which its brightness dims.
        /// </summary>
        public override void CollectProjectionRenderers(List<Renderer> into)
        {
            var fixture = ResolveTarget();
            if (fixture == null || fixture.objRenderers == null)
            {
                return;
            }

            foreach (var renderer in fixture.objRenderers)
            {
                var material = renderer != null ? renderer.sharedMaterial : null;
                if (material != null && material.shader != null && material.shader.name.EndsWith("/Projection") && !into.Contains(renderer))
                {
                    into.Add(renderer);
                }
            }
        }

        /// <summary>
        /// Hides the projection through <see cref="Renderer.forceRenderingOff"/>, which a scene
        /// does not save, so the renderers stay enabled or disabled as they were authored.
        /// </summary>
        public override void SetPreviewProjection(bool visible)
        {
            if (!_captured)
            {
                return;
            }

            foreach (var renderer in _projection)
            {
                if (renderer != null && renderer.forceRenderingOff == visible)
                {
                    renderer.forceRenderingOff = !visible;
                }
            }
        }

        public override void RefreshAfterPreview()
        {
            var fixture = ResolveTarget();
            if (fixture != null)
            {
                AlpsVrslAuthoredState.RestorePreview(fixture);
            }

            SetPreviewProjection(true);
            _captured = false;
        }

        public override void ConfigureGpu(int row, float[] defaults, int offset, float[] info, int infoOffset)
        {
            var fixture = ResolveTarget();
            if (fixture == null)
            {
                base.ConfigureGpu(row, defaults, offset, info, infoOffset);
                return;
            }

            AlpsShowPlayer.CaptureVRSLDmxInfo(fixture, info, infoOffset);
            AlpsVrslAuthoredState.ConfigurePreview(fixture, row, defaults[offset + AlpsShowLayout.FrameConeMeshLength]);
        }

        private void Reset()
        {
            ResolveTarget();
        }
    }
}
