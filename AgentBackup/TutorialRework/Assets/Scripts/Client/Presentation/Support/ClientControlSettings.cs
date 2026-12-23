using UnityEngine;

namespace VaticanDefendor.Client.Presentation
{
    public enum ClientControlMode
    {
        MapSwipe,
        TapConstruction
    }

    public static class ClientControlSettings
    {
        private const string ControlModeKey = "VaticanDefendor.Client.ControlMode";
        private const string CombinedDockKey = "VaticanDefendor.Client.CombinedDock";

        public static bool CombinedDock
        {
            get => PlayerPrefs.GetInt(CombinedDockKey, 1) == 1;
            set
            {
                PlayerPrefs.SetInt(CombinedDockKey, System.Convert.ToInt32(value));
                PlayerPrefs.Save();
            }
        }

        public static ClientControlMode Mode
        {
            get
            {
                if (PlayerPrefs.GetInt(ControlModeKey, 0) == 1)
                {
                    return ClientControlMode.TapConstruction;
                }
                return ClientControlMode.MapSwipe;
            }
            set
            {
                PlayerPrefs.SetInt(ControlModeKey, (int)value);
                PlayerPrefs.Save();
            }
        }
    }
}
