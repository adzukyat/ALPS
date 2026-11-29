using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace AdzukiSoft.ALPS.Tests
{
    /// <summary>
    /// Effects saved before a swing's amounts could spread had one number per axis
    /// (<c>swingPan</c>, <c>swingTilt</c>) for every fixture. They load as that number at every
    /// order position, so a show saved then plays as it did, and what is saved now keeps its
    /// spread amounts and its colour offset.
    /// </summary>
    public class AlpsSwingUpgradeTests
    {
        private const string ClipScriptGuid = "d62bbb8256244b56bbd2d9feac12e94c";
        private const string TempFolder = "Assets/AlpsSwingUpgradeTemp";

        [TearDown]
        public void TearDown()
        {
            AssetDatabase.DeleteAsset(TempFolder);
        }

        private static void AssertSame(float expected, AlpsSpreadValue value)
        {
            Assert.IsNotNull(value);
            Assert.AreEqual(AlpsSpreadMode.Same, value.mode);
            Assert.AreEqual(expected, value.value);
            Assert.AreEqual(expected, value.first);
            Assert.AreEqual(expected, value.second);
        }

        [Test]
        public void SavedAmounts_LoadAsTheSameAmountEverywhere()
        {
            var effect = JsonUtility.FromJson<AlpsNoteEffect>("{\"moveMotion\":1,\"swingPan\":25,\"swingTilt\":-10}");

            AssertSame(25f, effect.panSwing);
            AssertSame(-10f, effect.tiltSwing);
            Assert.AreEqual(0f, effect.colorOffset, "Colours saved then did not move on per fixture.");
        }

        [Test]
        public void AnEffectSavedWithoutAmounts_LoadsTheOldDefaults()
        {
            var effect = JsonUtility.FromJson<AlpsNoteEffect>("{\"moveMotion\":1}");

            AssertSame(40f, effect.panSwing);
            AssertSame(0f, effect.tiltSwing);
        }

        [Test]
        public void SavedAmounts_InsideASequence_LoadAndPlayAsBefore()
        {
            var json =
                "{\"bpm\":120,\"tracks\":[{\"id\":1,\"expanded\":true,\"lanes\":[0]}],\"notes\":[" +
                "{\"id\":2,\"track\":1,\"kind\":0,\"start\":0,\"length\":4,\"effect\":{\"moveMotion\":1,\"swingPan\":30,\"swingTilt\":12}}," +
                "{\"id\":3,\"track\":1,\"kind\":0,\"start\":4,\"length\":4,\"effect\":{\"moveMotion\":1,\"swingPan\":-15}}]," +
                "\"groups\":[],\"nextId\":4}";
            var sequence = JsonUtility.FromJson<AlpsSequence>(json);

            AssertSame(30f, sequence.notes[0].effect.panSwing);
            AssertSame(12f, sequence.notes[0].effect.tiltSwing);
            AssertSame(-15f, sequence.notes[1].effect.panSwing);
            AssertSame(0f, sequence.notes[1].effect.tiltSwing);
            AssertCompilesAsTheOldAmount(sequence, 0, 30f, 12f);
            AssertCompilesAsTheOldAmount(sequence, 1, -15f, 0f);
        }

        [Test]
        public void SpreadAmountsAndTheOffset_SurviveASave()
        {
            var effect = new AlpsNoteEffect
            {
                moveMotion = AlpsMoveMotion.Swing,
                panSwing = AlpsSpreadValue.OddEven(-40f, 40f),
                tiltSwing = AlpsSpreadValue.Spread(10f, -10f),
                colorOffset = 1.5f,
            };

            var reloaded = JsonUtility.FromJson<AlpsNoteEffect>(JsonUtility.ToJson(effect));

            Assert.AreEqual(AlpsSpreadMode.OddEven, reloaded.panSwing.mode);
            Assert.AreEqual(-40f, reloaded.panSwing.first);
            Assert.AreEqual(40f, reloaded.panSwing.second);
            Assert.AreEqual(AlpsSpreadMode.Spread, reloaded.tiltSwing.mode);
            Assert.AreEqual(10f, reloaded.tiltSwing.first);
            Assert.AreEqual(-10f, reloaded.tiltSwing.second);
            Assert.AreEqual(1.5f, reloaded.colorOffset);

            // Saved again after that, it still is not taken for an effect from before.
            var again = JsonUtility.FromJson<AlpsNoteEffect>(JsonUtility.ToJson(reloaded));
            Assert.AreEqual(AlpsSpreadMode.OddEven, again.panSwing.mode);
        }

        [Test]
        public void ASavedClipAsset_LoadsItsSwingsAsBefore()
        {
            if (!AssetDatabase.IsValidFolder(TempFolder))
            {
                AssetDatabase.CreateFolder("Assets", TempFolder.Substring("Assets/".Length));
            }

            // A show clip in the shape the ALPS Timeline window saved before the amounts spread.
            var path = TempFolder + "/OldSwings.asset";
            var yaml =
                "%YAML 1.1\n" +
                "%TAG !u! tag:unity3d.com,2011:\n" +
                "--- !u!114 &11400000\n" +
                "MonoBehaviour:\n" +
                "  m_ObjectHideFlags: 0\n" +
                "  m_CorrespondingSourceObject: {fileID: 0}\n" +
                "  m_PrefabInstance: {fileID: 0}\n" +
                "  m_PrefabAsset: {fileID: 0}\n" +
                "  m_GameObject: {fileID: 0}\n" +
                "  m_Enabled: 1\n" +
                "  m_EditorHideFlags: 0\n" +
                "  m_Script: {fileID: 11500000, guid: " + ClipScriptGuid + ", type: 3}\n" +
                "  m_Name: OldSwings\n" +
                "  m_EditorClassIdentifier:\n" +
                "  sequence:\n" +
                "    bpm: 120\n" +
                "    tracks:\n" +
                "    - id: 1\n" +
                "      expanded: 1\n" +
                "      lanes: 00000000\n" +
                "    notes:\n" +
                "    - id: 2\n" +
                "      track: 1\n" +
                "      kind: 0\n" +
                "      start: 0\n" +
                "      length: 4\n" +
                "      effect:\n" +
                "        moveMotion: 1\n" +
                "        swingPan: 22\n" +
                "        swingTilt: 7\n" +
                "    - id: 3\n" +
                "      track: 1\n" +
                "      kind: 0\n" +
                "      start: 4\n" +
                "      length: 4\n" +
                "      effect:\n" +
                "        moveMotion: 1\n" +
                "    nextId: 4\n";
            File.WriteAllText(Path.Combine(Path.GetDirectoryName(Application.dataPath), path), yaml);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);

            var clip = AssetDatabase.LoadAssetAtPath<AlpsShowClip>(path);
            Assert.IsNotNull(clip, "The saved clip did not import.");
            var notes = clip.sequence.notes;
            AssertSame(22f, notes[0].effect.panSwing);
            AssertSame(7f, notes[0].effect.tiltSwing);
            AssertSame(40f, notes[1].effect.panSwing);
            AssertSame(0f, notes[1].effect.tiltSwing);
            AssertCompilesAsTheOldAmount(clip.sequence, 0, 22f, 7f);

            // Saved again, it is written in the shape of now, which is not upgraded a second time.
            notes[0].effect.panSwing = AlpsSpreadValue.OddEven(22f, -22f);
            EditorUtility.SetDirty(clip);
            AssetDatabase.SaveAssets();
            var saved = File.ReadAllText(Path.Combine(Path.GetDirectoryName(Application.dataPath), path));
            StringAssert.Contains("panSwing:", saved);
            StringAssert.Contains("version: 1", saved);
            var effect = new AlpsNoteEffect();
            JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(notes[0].effect), effect);
            Assert.AreEqual(AlpsSpreadMode.OddEven, effect.panSwing.mode);
            Assert.AreEqual(-22f, effect.panSwing.second);
        }

        /// <summary>The note's effect row holds the amounts as one value for every position, which is how they played.</summary>
        private static void AssertCompilesAsTheOldAmount(AlpsSequence sequence, int note, float pan, float tilt)
        {
            var show = AlpsShowCompiler.CompileStandalone(sequence, 4, new Dictionary<int, int[]> { { 1, new[] { 0, 1, 2, 3 } } });
            var row = note * AlpsShowLayout.EffectStride;
            Assert.AreEqual(AlpsSpreadMode.Same, (AlpsSpreadMode)Mathf.RoundToInt(show.effects[row + AlpsShowLayout.MoveSwingPan + AlpsShowLayout.ValueMode]));
            Assert.AreEqual(pan, show.effects[row + AlpsShowLayout.MoveSwingPan + AlpsShowLayout.ValueA]);
            Assert.AreEqual(AlpsSpreadMode.Same, (AlpsSpreadMode)Mathf.RoundToInt(show.effects[row + AlpsShowLayout.MoveSwingTilt + AlpsShowLayout.ValueMode]));
            Assert.AreEqual(tilt, show.effects[row + AlpsShowLayout.MoveSwingTilt + AlpsShowLayout.ValueA]);
        }
    }
}
