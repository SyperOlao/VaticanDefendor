using Unity.Mathematics;

public static class CombatRenderColor
{
    public static float4 UpgradeColor(int Level)
    {
        if (Level <= 0)
        {
            return float4.zero;
        }
        if (Level == 1)
        {
            return new float4(0.12f, 0.62f, 1, 1);
        }
        if (Level == 2)
        {
            return new float4(0.64f, 0.2f, 1, 1);
        }
        return new float4(1, 0.58f, 0.12f, 1);
    }

    public static float4 ToLinear(float4 Color)
    {
        Color.xyz = math.select(math.pow((Color.xyz + 0.055f) / 1.055f, 2.4f), Color.xyz / 12.92f, Color.xyz <= 0.04045f);
        return Color;
    }
}
