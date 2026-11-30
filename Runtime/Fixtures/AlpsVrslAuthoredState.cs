using UnityEngine;
using AdzukiSoft.ALPS.Vrsl;

namespace AdzukiSoft.ALPS
{
    /// <summary>
    /// What <see cref="AlpsShowPlayer.ConfigureVRSLDmx"/> changes on a VRSL fixture, kept around
    /// the preview's DMX setup (<see cref="ConfigurePreview"/>). VRSL draws a fixture from the
    /// property block its script builds from these fields, so the preview writes them, has the
    /// block built and puts them straight back: the block holds the DMX setup while every field
    /// a scene saves stays as it was authored. So nothing needs registering with the Timeline
    /// window's animation mode, where every field costs about a quarter of a millisecond each
    /// time Timeline rebuilds its graph (seconds on a rig of a few hundred fixtures), and
    /// building the block again from the fields (<see cref="RestorePreview"/>) is all it takes
    /// to put a fixture back.
    /// </summary>
    public sealed class AlpsVrslAuthoredState
    {
        private bool _dmx;
        private bool _strobe;
        private bool _autoSpin;
        private bool _fineChannels;
        private int _channel;
        private int _universe;
        private bool _nineUniverses;
        private bool _sectors;
        private bool _singleChannel;
        private float _pan;
        private float _tilt;
        private float _intensity;
        private Color _tint;
        private float _coneLength;
        private float _maxConeLength;

        /// <summary>
        /// Readies <paramref name="fixture"/> for the preview on DMX grid row <paramref name="row"/>:
        /// its property block takes the DMX setup, and its fields stay as they are.
        /// </summary>
        public static void ConfigurePreview(VRStageLighting_DMX_Static fixture, int row, float baseConeLength)
        {
            var authored = new AlpsVrslAuthoredState();
            authored.Capture(fixture);
            AlpsShowPlayer.ConfigureVRSLDmx(fixture, row, baseConeLength);
            authored.Restore(fixture);
        }

        /// <summary>Puts <paramref name="fixture"/> back as it was authored: its property block built again from its fields.</summary>
        public static void RestorePreview(VRStageLighting_DMX_Static fixture)
        {
            fixture._UpdateInstancedProperties();
        }

        private void Capture(VRStageLighting_DMX_Static fixture)
        {
            _dmx = fixture.enableDMXChannels;
            _strobe = fixture.enableStrobe;
            _autoSpin = fixture.enableAutoSpin;
            _fineChannels = fixture.enableFineChannels;
            _channel = fixture.dmxChannel;
            _universe = fixture.dmxUniverse;
            _nineUniverses = fixture.nineUniverseMode;
            _sectors = fixture.useLegacySectorMode;
            _singleChannel = fixture.singleChannelMode;
            _pan = fixture.panOffsetBlueGreen;
            _tilt = fixture.tiltOffsetBlue;
            _intensity = fixture.globalIntensity;
            _tint = fixture.lightColorTint;
            _coneLength = fixture.coneLength;
            _maxConeLength = fixture.maxConeLength;
        }

        /// <summary>Puts the captured fields back, leaving the property block as it is.</summary>
        private void Restore(VRStageLighting_DMX_Static fixture)
        {
            fixture.enableDMXChannels = _dmx;
            fixture.enableStrobe = _strobe;
            fixture.enableAutoSpin = _autoSpin;
            fixture.enableFineChannels = _fineChannels;
            fixture.dmxChannel = _channel;
            fixture.dmxUniverse = _universe;
            fixture.nineUniverseMode = _nineUniverses;
            fixture.useLegacySectorMode = _sectors;
            fixture.singleChannelMode = _singleChannel;
            fixture.panOffsetBlueGreen = _pan;
            fixture.tiltOffsetBlue = _tilt;
            fixture.globalIntensity = _intensity;
            fixture.lightColorTint = _tint;
            fixture.coneLength = _coneLength;
            fixture.maxConeLength = _maxConeLength;
        }
    }
}
