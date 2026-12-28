using System.Collections.Generic;

namespace AdzukiSoft.ALPS
{
    /// <summary>
    /// An <see cref="AlpsSequence"/> flattened into the arrays laid out by
    /// <see cref="AlpsShowLayout"/>, plus the fixtures they refer to. The same object feeds the
    /// editor preview, the build and the Udon player.
    /// </summary>
    public class AlpsCompiledShow
    {
        /// <summary>Note rows, <see cref="AlpsShowLayout.NoteStride"/> each, sorted by kind, track and lane position.</summary>
        public float[] notes = new float[0];

        /// <summary>Effect rows, <see cref="AlpsShowLayout.EffectStride"/> each, one per note of the sequence.</summary>
        public float[] effects = new float[0];

        /// <summary>Tempo rows, <see cref="AlpsShowLayout.TempoStride"/> each, at least one.</summary>
        public float[] tempo = { 0f, 0f, AlpsSequence.DefaultBpm / 60f };

        public float[] colors = new float[0];
        public float[] gobos = new float[0];
        public string[] userNames = new string[0];

        /// <summary>Order position and mirror flag of every target member, two entries each, per run of notes that share them.</summary>
        public int[] positions = new int[0];

        /// <summary>
        /// Where each time bucket's notes of each kind start in <see cref="bucketNotes"/>,
        /// <see cref="AlpsShowLayout.KindCount"/> entries per bucket and one more, so the last
        /// one has an end.
        /// </summary>
        public int[] bucketStart = new int[0];

        /// <summary>The notes each time bucket lists, in note order.</summary>
        public int[] bucketNotes = new int[0];

        /// <summary>Length of one time bucket in beats.</summary>
        public float bucketBeats = 1f;

        /// <summary>The beat where bucket 0 starts.</summary>
        public float bucketOrigin;

        /// <summary>Members of every target.</summary>
        public int[] groupCount = new int[0];

        /// <summary>Fixture position inside each target, one row of <see cref="fixtureCount"/> per target, -1 for non members.</summary>
        public int[] groupIndex = new int[0];

        /// <summary>Number of fixture columns in <see cref="groupIndex"/>.</summary>
        public int fixtureCount;

        /// <summary>
        /// Where the sequence starts on the director's Timeline, in seconds: sequence time 0 is
        /// the show clip's start, so the player and the preview hand the shader the director's
        /// time minus this.
        /// </summary>
        public double sequenceStart;

        /// <summary>Every fixture the show drives, in the index order the arrays use.</summary>
        public readonly List<AlpsFixture> fixtures = new List<AlpsFixture>();

        /// <summary>
        /// The penlight areas whose slots the show drives, and the penlight section of the
        /// show data laid out for them (<see cref="AlpsPenlight"/>).
        /// </summary>
        public readonly List<AlpsPenlightArea> penlightAreas = new List<AlpsPenlightArea>();

        public float[] penlight = new float[0];

        /// <summary>Problems found while compiling. Errors stop a build.</summary>
        public readonly List<string> errors = new List<string>();

        public readonly List<string> warnings = new List<string>();

        public int NoteCount => notes.Length / AlpsShowLayout.NoteStride;

        public int EffectCount => effects.Length / AlpsShowLayout.EffectStride;

        public int BucketCount => bucketStart.Length > 0 ? (bucketStart.Length - 1) / AlpsShowLayout.KindCount : 0;

        public int FixtureCount => fixtures.Count;

        /// <summary>Whether the show has anything to play: a note on a track with fixtures.</summary>
        public bool HasNotes => notes.Length > 0;

        /// <summary>
        /// The beat at <paramref name="seconds"/> of sequence time, the way the evaluator turns
        /// the time into a beat: the last tempo row starting at or before the time sets the tempo.
        /// </summary>
        public double BeatAt(double seconds)
        {
            var stride = AlpsShowLayout.TempoStride;
            var row = 0;
            for (var i = 1; (i + 1) * stride <= tempo.Length; i++)
            {
                if (tempo[i * stride + AlpsShowLayout.TempoSeconds] > seconds)
                {
                    break;
                }

                row = i * stride;
            }

            return tempo[row + AlpsShowLayout.TempoBeat] + (seconds - tempo[row + AlpsShowLayout.TempoSeconds]) * tempo[row + AlpsShowLayout.TempoBeatsPerSecond];
        }

        /// <summary>The sequence seconds at <paramref name="beat"/>, the inverse of <see cref="BeatAt"/>.</summary>
        public double SecondsAt(double beat)
        {
            var stride = AlpsShowLayout.TempoStride;
            var row = 0;
            for (var i = 1; (i + 1) * stride <= tempo.Length; i++)
            {
                if (tempo[i * stride + AlpsShowLayout.TempoBeat] > beat)
                {
                    break;
                }

                row = i * stride;
            }

            return tempo[row + AlpsShowLayout.TempoSeconds] + (beat - tempo[row + AlpsShowLayout.TempoBeat]) / tempo[row + AlpsShowLayout.TempoBeatsPerSecond];
        }
    }
}
