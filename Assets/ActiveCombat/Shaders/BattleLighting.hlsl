#ifndef VATICAN_DEFENDOR_BATTLE_LIGHTING
#define VATICAN_DEFENDOR_BATTLE_LIGHTING

TEXTURE2D(_BattleInfluence);
SAMPLER(sampler_BattleInfluence);
float4 _BattleArea;
float4 _HeroLight;

half4 SampleBattleInfluence(float2 Position, out half Warmth)
{
    float2 Coordinates = (Position * _BattleArea.z - _BattleArea.xy) * _BattleArea.w;
    half Border = saturate((0.5 - max(abs(Coordinates.x - 0.5), abs(Coordinates.y - 0.5))) * 12);
    half4 Influence = SAMPLE_TEXTURE2D(_BattleInfluence, sampler_BattleInfluence, Coordinates) * Border;
    float2 Offset = Position - _HeroLight.xz;
    half Lantern = _HeroLight.w * exp2(-dot(Offset, Offset) * 0.29);
    Warmth = saturate(Influence.r * 1.16h + Lantern * 0.68h);
    return Influence;
}

#endif
