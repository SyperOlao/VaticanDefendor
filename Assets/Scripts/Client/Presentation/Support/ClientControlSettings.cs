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
