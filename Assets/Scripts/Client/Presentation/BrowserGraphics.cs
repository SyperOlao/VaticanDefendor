#if UNITY_WEBGL
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

public static class BrowserGraphics
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSplashScreen)]
    private static void Initialize()
    {
        if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.OpenGLES3)
        {
            QualitySettings.renderPipeline = Resources.Load<UniversalRenderPipelineAsset>("BrowserForwardPipeline");
        }
    }
}
#endif
