using UnityEngine;
using VaticanDefendor.Construction;

namespace VaticanDefendor.Content
{
    [CreateAssetMenu(menuName = "VaticanDefendor/Content/Client Presentation")]
    public sealed class ClientPresentationDefinition : ScriptableObject
    {
        [SerializeField] private Vector3 _battleCameraOffset = new Vector3(0, 10.01f, -13.09f);
        [SerializeField] private Shader _battleBackdropShader;
        [SerializeField] private Texture2D[] _battleBackdrops = System.Array.Empty<Texture2D>();
        [SerializeField] private float _mapHeight = 45;
        [SerializeField] private float _mapSize = 22;
        [SerializeField, Min(0.1f)] private float _mapExplorationRadius = 12;
        [SerializeField] private float _joystickRadius = 52;
        [SerializeField] private float _runRadius = 64;
        [SerializeField] private float _centerRadius = 18;
        [SerializeField, Min(1)] private float MapSwipeThreshold = 64;
        [SerializeField] private float _tapSeconds = 0.18f;
        [SerializeField] private float _wheelRadius = 105;
        [SerializeField] private float _buttonSize = 82;
        [SerializeField, Min(80)] private float _buildingPaletteHeight = 120;
        [SerializeField, Range(2, 6)] private int _buildingCardsVisible = 4;
        [SerializeField, Min(0)] private float _buildingCardSpacing = 8;
        [SerializeField, Range(0.4f, 1f)] private float _maximumViewportAspect = 0.65f;
        [SerializeField, Min(0.1f)] private float _wallHeightMeters = 2f;
        [SerializeField, Min(0.1f)] private float _sawmillHeightMeters = 5f;
        [SerializeField, Min(0.1f)] private float _towerHeightMeters = 5.3f;
        [SerializeField, Min(0.1f)] private float _quarryHeightMeters = 2.8f;
        [SerializeField, Min(0.1f)] private float _ironMineHeightMeters = 3.75f;
        [SerializeField, Min(0.1f)] private float _forgeHeightMeters = 4.4f;
        [SerializeField, Min(0.1f)] private float _healingShrineHeightMeters = 2f;
        [SerializeField, Min(0.1f)] private float _churchHeightMeters = 6.3f;
        [SerializeField] private Color _rareWeapon = new Color(0.12f, 0.65f, 1f);
        [SerializeField] private Color _epicWeapon = new Color(0.76f, 0.26f, 1f);
        [SerializeField] private Color _legendaryWeapon = new Color(1f, 0.64f, 0.09f);
        [SerializeField] private Light _heroLantern;
        [SerializeField] private Light _churchLantern;
        [SerializeField] private Light _buildingLantern;
        [SerializeField] private Light _wallTorch;
        [SerializeField, Min(1)] private int WallTorchSegmentInterval = 3;
        [SerializeField] private Material _obstructingBuildingMaterial;
        [SerializeField, Range(0.05f, 0.5f)] private float _obstructingBuildingOpacity = 0.14f;
        [SerializeField] private GameObject _buildingSmoke;
        [SerializeField] private GameObject _buildingFire;
        [SerializeField, Min(0.1f)] private float _collapseSeconds = 1.25f;
        [SerializeField, Range(0, 1)] private float _smokeHealthFraction = 0.65f;
        [SerializeField, Range(0, 1)] private float _fireHealthFraction = 0.3f;
        [SerializeField, Min(0.01f)] private float _buildingFadeInSeconds = 0.11f;
        [SerializeField, Min(0.01f)] private float _buildingFadeOutSeconds = 0.22f;

        [SerializeField] private float _cameraImpactScale = 0.5f;
        [SerializeField, Min(0.1f)] private float ImpactPreviewTimeoutSeconds = 1.5f;
        [SerializeField, Min(0.01f)] private float ImpactReconciliationSeconds = 0.12f;
        [SerializeField, Min(0.1f)] private float _pickupMeshScale = 1;
        [SerializeField] private Mesh _woodPickupMesh;
        [SerializeField] private Material _woodPickupMaterial;
        [SerializeField] private Mesh _stonePickupMesh;
        [SerializeField] private Material _stonePickupMaterial;
        [SerializeField] private Color _woodPickupColor = new Color(0.65f, 0.39f, 0.16f);
        [SerializeField] private Color _stonePickupColor = new Color(0.50f, 0.55f, 0.57f);
        [SerializeField] private Color _ironPickupColor = new Color(0.58f, 0.70f, 0.76f);
        [SerializeField] private Mesh _ironChestBody;
        [SerializeField] private Mesh _ironChestLid;
        [SerializeField] private Material _ironChestMaterial;
        [SerializeField] private Color _infiniteWoodColor = new Color(1f, 0.74f, 0.28f);
        [SerializeField] private Color _infiniteStoneColor = new Color(0.48f, 0.84f, 1f);

        public float PickupMeshScale => _pickupMeshScale;
        public Mesh WoodPickupMesh => _woodPickupMesh;
        public Material WoodPickupMaterial => _woodPickupMaterial;
        public Mesh StonePickupMesh => _stonePickupMesh;
        public Material StonePickupMaterial => _stonePickupMaterial;
        public Color WoodPickupColor => _woodPickupColor;
        public Color StonePickupColor => _stonePickupColor;
        public Color IronPickupColor => _ironPickupColor;
        public Mesh IronChestBody => _ironChestBody;
        public Mesh IronChestLid => _ironChestLid;
        public Material IronChestMaterial => _ironChestMaterial;

        public float CameraImpactScale => _cameraImpactScale;
        public float ImpactPreviewTimeout => ImpactPreviewTimeoutSeconds;
        public float ImpactReconciliationDuration => ImpactReconciliationSeconds;
        public Vector3 BattleCameraOffset => _battleCameraOffset;
        public Shader BattleBackdropShader => _battleBackdropShader;
        public float MapHeight => _mapHeight;
        public float MapSize => _mapSize;
        public float MapExplorationRadius => _mapExplorationRadius;
        public float JoystickRadius => _joystickRadius;
        public float RunRadius => _runRadius;
        public float CenterRadius => _centerRadius;
        public float MapSwipeDistance => MapSwipeThreshold;
        public float TapSeconds => _tapSeconds;
        public float WheelRadius => _wheelRadius;
        public float ButtonSize => _buttonSize;
        public float BuildingPaletteHeight => _buildingPaletteHeight;
        public int BuildingCardsVisible => _buildingCardsVisible;
        public float BuildingCardSpacing => _buildingCardSpacing;
        public float MaximumViewportAspect => _maximumViewportAspect;
        public Light HeroLantern => _heroLantern;
        public Light ChurchLantern => _churchLantern;
        public Light BuildingLantern => _buildingLantern;
        public Light WallTorch => _wallTorch;
        public int WallTorchInterval => WallTorchSegmentInterval;
        public Material ObstructingBuildingMaterial => _obstructingBuildingMaterial;
        public float ObstructingBuildingOpacity => _obstructingBuildingOpacity;
        public GameObject BuildingSmoke => _buildingSmoke;
        public GameObject BuildingFire => _buildingFire;
        public float CollapseSeconds => _collapseSeconds;
        public float SmokeHealthFraction => _smokeHealthFraction;
        public float FireHealthFraction => _fireHealthFraction;
        public float BuildingFadeInSeconds => _buildingFadeInSeconds;
        public float BuildingFadeOutSeconds => _buildingFadeOutSeconds;

        public Vector4 WeaponColor(WeaponRarity rarity) => rarity switch
        {
            WeaponRarity.Rare => _rareWeapon,
            WeaponRarity.Epic => _epicWeapon,
            WeaponRarity.Legendary => _legendaryWeapon,
            _ => Color.clear
        };

        public Texture2D BattleBackdropForSeed(int Seed)
        {
            if (_battleBackdrops.Length == 0)
            {
                return null;
            }
            var Random = Unity.Mathematics.Random.CreateFromIndex(unchecked((uint)Seed & int.MaxValue));
            return _battleBackdrops[Random.NextInt(_battleBackdrops.Length)];
        }

        public float BuildingHeightMeters(StructureKind Kind)
        {
            switch (Kind)
            {
                case StructureKind.Wall: return _wallHeightMeters;
                case StructureKind.Sawmill: return _sawmillHeightMeters;
                case StructureKind.Tower: return _towerHeightMeters;
                case StructureKind.Quarry: return _quarryHeightMeters;
                case StructureKind.IronMine: return _ironMineHeightMeters;
                case StructureKind.Forge: return _forgeHeightMeters;
                case StructureKind.HealingShrine: return _healingShrineHeightMeters;
                case StructureKind.Church: return _churchHeightMeters;
                default: throw new System.ArgumentOutOfRangeException(nameof(Kind), Kind, "Expected a permanent building.");
            }
        }

        public Color InfiniteDepositColor(ResourceKind Kind)
        {
            if (Kind == ResourceKind.Wood)
            {
                return _infiniteWoodColor;
            }
            return _infiniteStoneColor;
        }
    }
}
