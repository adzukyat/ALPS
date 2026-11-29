using UnityEngine;

namespace AdzukiSoft.ALPS
{
    /// <summary>
    /// A saved clip setup that old lighting clips could load, save to, or follow while synced.
    /// Shows have no profiles now; the asset stays so the converter can read the clips that
    /// followed one, and nothing makes new ones.
    /// </summary>
    public class AlpsClipProfile : ScriptableObject
    {
        public AlpsClipEffectSet data = AlpsClipEffectSet.CreateNew();

        private void OnValidate()
        {
            if (data == null)
            {
                data = AlpsClipEffectSet.CreateNew();
            }
        }
    }
}
