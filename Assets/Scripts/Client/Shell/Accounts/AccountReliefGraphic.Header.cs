#if !UNITY_SERVER || UNITY_EDITOR
using UnityEngine;
using UnityEngine.UI;
using Symbol = VaticanDefendor.Client.Accounts.AccountHubIcon.Symbol;

namespace VaticanDefendor.Client.Accounts
{
    internal sealed partial class AccountReliefGraphic
    {
        private enum Portrait { Unselected, Guard, Knight, Monk }

        private Portrait _portrait;
        private Color _avatarColor;
        private bool _monogram;
        private float _experienceFill;

        internal void ConfigureExperience(float fraction)
        {
            _surface = Surface.Experience;
            _experienceFill = Mathf.Clamp01(fraction);
            SetVerticesDirty();
        }

        internal static bool HasAvatarPortrait(string assetKey) =>
            assetKey is "avatars/guard" or "avatars/knight" or "avatars/monk";

        internal void ConfigureAvatar(string assetKey, Color background, bool monogram)
        {
            _surface = Surface.Icon;
            _isAvatar = true;
            _portrait = assetKey switch
            {
                "avatars/guard" => Portrait.Guard,
                "avatars/knight" => Portrait.Knight,
                "avatars/monk" => Portrait.Monk,
                _ => Portrait.Unselected
            };
            _avatarColor = background;
            _monogram = monogram;
            SetVerticesDirty();
        }

        private void DrawAvatar(IconMesh art)
        {
            DrawShieldBase(art, ColorCode(Color.Lerp(_avatarColor, Color.white, 0.18f)),
                ColorCode(Color.Lerp(_avatarColor, Color.black, 0.48f)));
            if (_monogram)
            {
                return;
            }
            switch (_portrait)
            {
                case Portrait.Guard:
                    DrawHelmet(art, 0xe8e1cc, 0x5f6868);
                    break;
                case Portrait.Knight:
                    DrawHelmet(art, 0xf3cc8e, 0x84643f);
                    art.Box(-2, -7, 2, 17, 0xffe8af, 0x946945);
                    art.Solid(0xbd665d, new(-5, 17), new(0, 27), new(7, 20), new(3, 17));
                    break;
                case Portrait.Monk:
                    art.Face(0xb1b184, 0x4b573f, new(-22, -10), new(-20, 7), new(-12, 20), new(0, 25),
                        new(12, 20), new(20, 7), new(22, -10), new(14, -20), new(0, -26), new(-15, -20));
                    art.Face(0x574843, 0x322529, new(-11, -3), new(-12, 9), new(0, 17), new(12, 9),
                        new(10, -3), new(0, -12));
                    art.Face(0xe5b89b, 0x92664b, new(-8, -2), new(-8, 5), new(4, 10), new(9, 4),
                        new(7, -3), new(0, -8));
                    art.Box(-2, -23, 2, -15, 0xe5bb75, 0x95704c);
                    break;
                default:
                    art.Face(0xa9aaa0, 0x5c686d, new(-10, 16), new(0, 21), new(10, 16),
                        new(11, 7), new(7, 0), new(-7, 0), new(-11, 7));
                    art.Face(0x899396, 0x495459, new(-21, -15), new(-16, -8), new(-8, -4),
                        new(8, -4), new(16, -8), new(21, -15), new(0, -25));
                    break;
            }
        }

        private static int ColorCode(Color32 value) => (value.r << 16) | (value.g << 8) | value.b;

        private static void DrawLevel(IconMesh art)
        {
            art.Face(0xffdf9c, 0x86502e, new(-30, 17), new(0, 35), new(31, 17), new(31, -15), new(0, -35), new(-30, -15));
            art.Face(0xb87f4d, 0x56312e, new(-24, 14), new(0, 28), new(24, 14), new(24, -12), new(0, -27), new(-24, -12));
            art.Face(0xffeab9, 0xc58b4c, new(0, 15), new(-16, -3), new(-7, -5), new(0, 3));
            art.Face(0xf4bf74, 0x95643b, new(0, 15), new(16, -3), new(7, -5), new(0, 3));
            art.Face(0xf3c47a, 0xae7040, new(0, -3), new(-13, -13), new(-5, -16), new(0, -12));
            art.Face(0xd8a261, 0x8b5836, new(0, -3), new(13, -13), new(5, -16), new(0, -12));
        }

        private static void DrawEnergy(IconMesh art)
        {
            // Split the concave silhouette across the waist so both halves share an edge.
            art.Face(0xffdb70, 0x9b4518, new(-32, -8), new(-6, 37), new(26, 40), new(9, 11), new(-7, -6));
            art.Face(0xf39224, 0x863217, new(-7, -6), new(9, 11), new(34, 13), new(-21, -42));
            art.Face(0xfffbc1, 0xffc333, new(-32, -5), new(-6, 37), new(26, 40), new(5, 9), new(-4, -3));
            art.Face(0xffef86, 0xffad1c, new(-4, -3), new(5, 9), new(33, 13), new(-21, -39));

            art.Face(0xffef68, 0xffb108, new(-25, -1), new(-4, 33), new(18, 35), new(0, 5), new(-1, 1));
            art.Face(0xffb419, 0xf07609, new(18, 35), new(26, 40), new(5, 9), new(0, 5));
            art.Face(0xffd12a, 0xff8a0a, new(-1, 1), new(0, 5), new(23, 9), new(-14, -29));
            art.Face(0xffaa12, 0xe8600a, new(23, 9), new(33, 13), new(-21, -39), new(-14, -29));
            art.Solid(0xffffd4, new(-27, -2), new(-6, 37), new(16, 39), new(-3, 32));
            art.Solid(0xfff59c, new(-1, 1), new(-14, -29), new(-4, -3), new(-24, -2));
        }

        private static void DrawGear(IconMesh art)
        {
            const int teeth = 8;
            var vertices = new Vector2[teeth * 4 + 2];
            for (int index = 0; index < teeth * 4; index++)
            {
                float angle = (index + 0.5f) * (Mathf.PI * 2 / (teeth * 4));
                int edge = index % 4;
                float radius = edge is 1 or 2 ? 36 : 27;
                vertices[index + 1] = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
            }
            vertices[^1] = vertices[1];
            art.Face(0xbd8657, 0x5a3832, vertices);
            art.Face(0xffd89b, 0x7d4d36, new(-23, 0), new(-17, 16), new(0, 24),
                new(17, 16), new(23, 0), new(17, -16), new(0, -24), new(-17, -16));
            art.Face(0x513437, 0x211b24, new(-12, 0), new(-8, 9), new(0, 13), new(8, 9),
                new(12, 0), new(8, -9), new(0, -13), new(-8, -9));
        }

        private static void DrawPlay(IconMesh art)
        {
            art.Face(0xae6c45, 0x663829, new(-19, 19), new(29, -4), new(-19, -28));
            art.Face(0xffe7ac, 0xcc955b, new(-22, 26), new(26, 0), new(-22, -24));
            art.Face(0xeaba7b, 0xa36a42, new(-16, 17), new(16, 0), new(-16, -16));
        }

        private static void DrawActionPlate(VertexHelper mesh, Rect rect)
        {
            var art = new IconMesh(mesh, Vector2.zero, 1);
            art.Cut(Rect.MinMaxRect(rect.xMin, rect.yMin, rect.xMax, rect.yMax - 4), 20, 0x442731, 0x1b1317);
            Rect rim = Rect.MinMaxRect(rect.xMin + 1, rect.yMin + 6, rect.xMax - 1, rect.yMax);
            art.Cut(rim, 20, 0xffd795, 0x8b5338);
            Rect face = Rect.MinMaxRect(rim.xMin + 5, rim.yMin + 6, rim.xMax - 5, rim.yMax - 5);
            art.Cut(face, 14, 0xa54d4d, 0x49212b);
            art.Box(face.xMin + 15, face.yMax - 2, face.xMax - 15, face.yMax, 0xce7770, 0xa75353);
            art.Box(rim.center.x - 48, rim.yMax - 2, rim.center.x + 48, rim.yMax, 0xffebbb, 0xd6a36f);
        }

        private static void DrawDockFrame(VertexHelper mesh, Rect rect)
        {
            var art = new IconMesh(mesh, rect.center, 1);
            float x = rect.width * 0.5f;
            float y = rect.height * 0.5f;
            art.Cut(Rect.MinMaxRect(-x, -y, x, y), 20, 0x4c3025, 0x100b0e);
            art.Cut(Rect.MinMaxRect(-x + 1, -y + 4, x - 1, y - 1), 19, 0xe7be82, 0x755039);
            art.Cut(Rect.MinMaxRect(-x + 3, -y + 6, x - 3, y - 3), 18, 0x674737, 0x352124);
            art.Cut(Rect.MinMaxRect(-x + 6, -y + 9, x - 6, y - 6), 15, 0x100d11, 0x996c49);
            art.Cut(Rect.MinMaxRect(-x + 7, -y + 10, x - 7, y - 7), 14, 0x19151a, 0x312426);
            for (int side = -1; side <= 1; side += 2)
            {
                float edge = side * x;
                float cap = edge - side * 20;
                art.Face(0xffdf9f, 0xa56838, new(edge, y - 20), new(cap, y), new(cap, y - 6), new(edge - side * 6, y - 20));
                art.Face(0xc8955c, 0x804632, new(edge, 23 - y), new(cap, 3 - y), new(cap, 9 - y), new(edge - side * 6, 23 - y));
                float stud = edge - side * 7;
                art.Solid(0x28181a, new(stud - 6, 2), new(stud, 12), new(stud + 6, 2), new(stud, -8));
                art.Face(0xffdc92, 0x965130, new(stud - 4, 2), new(stud, 9), new(stud + 4, 2), new(stud, -5));
            }
        }

        private void DrawTab(VertexHelper mesh, Rect rect)
        {
            var plate = new IconMesh(mesh, Vector2.zero, 1);
            bool home = _symbol == Symbol.Home;
            float corner = home ? 18 : 13;
            plate.Cut(rect, corner, 0x392020, 0x0d0a0e);
            Rect rim = Rect.MinMaxRect(rect.xMin + 1, rect.yMin + 4, rect.xMax - 1, rect.yMax);
            plate.Cut(rim, corner, _active ? 0xffe6a4 : 0xb69a73, _active ? 0xae663a : 0x513932);
            Rect bevel = Rect.MinMaxRect(rim.xMin + 3, rim.yMin + 3, rim.xMax - 3, rim.yMax - 3);
            plate.Cut(bevel, corner - 2, _active ? 0xa75148 : 0x58463c, _active ? 0x5c2029 : 0x231920);
            Rect face = Rect.MinMaxRect(bevel.xMin + 3, bevel.yMin + 4, bevel.xMax - 3, bevel.yMax - 3);
            plate.Cut(face, corner - 4, _active ? 0x8e383f : 0x413537, _active ? 0x401823 : 0x201c24);
            if (_active)
            {
                plate.Box(rim.center.x - 24, rim.yMax - 3, rim.center.x + 24, rim.yMax, 0xffefbf, 0xe7a454);
            }

            float size = Mathf.Min(face.width, face.height) * 0.92f;
            var art = new IconMesh(mesh, face.center, size / 91);
            switch (_symbol)
            {
                case Symbol.Shop: DrawCoffer(art); break;
                case Symbol.Rating: DrawCup(art); break;
                case Symbol.Home: DrawChapel(art); break;
                case Symbol.Prestige: DrawJewel(art); break;
                case Symbol.Profile: DrawKnight(art); break;
            }
        }

        private static void DrawCoffer(IconMesh art)
        {
            art.Cut(Rect.MinMaxRect(-41, -35, 41, 22), 8, 0x43241d, 0x180f15);
            art.Cut(Rect.MinMaxRect(-38, -30, 38, 6), 4, 0xbb5640, 0x552127);
            art.Box(-36, -18, 36, -15, 0x402022, 0xb95c42);
            art.Face(0xff9d60, 0x8c3227, new(-39, 5), new(-35, 20), new(-26, 30), new(26, 30), new(35, 20), new(39, 5));
            art.Box(-32, 18, 32, 21, 0xffbf78, 0x8c3c2b);
            art.Box(-38, 1, 38, 6, 0xffe599, 0xbd6e34);
            art.Box(-38, -4, 38, 1, 0x3e1a20, 0x6a2a27);
            art.Cut(Rect.MinMaxRect(-39, -31, 39, -24), 3, 0xf0b564, 0x7d4426);
            for (int side = -1; side <= 1; side += 2)
            {
                float x = side * 26;
                art.Face(0xffe095, 0xa76230, new(x - 5, 6), new(x - 5 - side * 6, 30), new(x + 5 - side * 6, 30), new(x + 5, 6));
                art.Box(x - 5, -27, x + 5, 5, 0xffce70, 0x96552f);
                art.Box(x - 4, -25, x - 2, 4, 0xffefb5, 0xd69550);
                art.Box(x - 2, -21, x + 2, -17, 0xffda86, 0x6c3823);
            }
            art.Cut(Rect.MinMaxRect(-13, -17, 13, 11), 5, 0x713523, 0x401e20);
            art.Cut(Rect.MinMaxRect(-11, -14, 11, 10), 4, 0xffefad, 0xc07730);
            art.Cut(Rect.MinMaxRect(-4, -4, 4, 4), 2, 0x351921, 0x53271e);
            art.Solid(0x442123, new(0, -1), new(-3, -9), new(3, -9));
        }

        private static void DrawCup(IconMesh art)
        {
            for (int side = -1; side <= 1; side += 2)
            {
                art.Face(0xffdc87, 0xbf7438, new(side * 20, 24), new(side * 38, 24), new(side * 42, 17), new(side * 20, 17));
                art.Face(0xffdb82, 0xb0672d, new(side * 42, 17), new(side * 39, 1), new(side * 32, 5), new(side * 34, 17));
                art.Face(0xe4a45c, 0x8c4423, new(side * 39, 1), new(side * 30, -7), new(side * 14, -9),
                    new(side * 15, -3), new(side * 26, -1), new(side * 32, 5));
            }
            art.Box(-6, -25, 6, -9, 0x8b4526, 0xffd77d);
            art.Face(0xffda81, 0xa3562e, new(-18, -27), new(-5, -19), new(5, -19), new(18, -27));
            art.Cut(Rect.MinMaxRect(-25, -38, 25, -26), 4, 0xc18246, 0x482733);
            art.Box(-23, -29, 23, -25, 0xffec9e, 0xd18d39);
            art.Box(-13, -36, 13, -31, 0xe7ac58, 0xb27440);
            art.Face(0xf8bd55, 0x934325, new(-27, 29), new(27, 29), new(22, 1), new(13, -11),
                new(0, -17), new(-13, -11), new(-22, 1));
            art.Face(0xffec9f, 0xd48031, new(-23, 26), new(10, 26), new(9, -5), new(0, -14), new(-13, -8), new(-20, 3));
            art.Face(0xfff3bd, 0xe5a34c, new(-20, 22), new(-14, 22), new(-12, 0), new(-16, 5));
            art.Cut(Rect.MinMaxRect(-30, 24, 30, 35), 4, 0xfff3b4, 0xd6913e);
            art.Box(-22, 28, 22, 31, 0x935026, 0xd88436);
            art.Face(0xa32a37, 0x711829, new(-9, 11), new(0, 19), new(9, 11), new(0, -1));
            art.Solid(0xff7963, new(-8, 11), new(0, 18), new(0, 8));
        }

        private static void DrawChapel(IconMesh art)
        {
            art.Box(-23, -31, 23, 3, 0xeac592, 0x97644c);
            art.Box(-12, 0, 12, 19, 0xffdfa3, 0xab714c);
            art.Face(0xb65a43, 0x702830, new(-18, 16), new(0, 35), new(18, 16));
            art.Solid(0xe68c54, new(-18, 16), new(0, 35), new(-3, 16));
            art.Box(-17, 14, 17, 17, 0xffdd8d, 0x8c462e);
            art.Box(-1.6f, 32, 1.6f, 44, 0xffefa4, 0xe49d48);
            art.Box(-6, 37, 6, 40, 0xffeda4, 0xe49d48);
            art.Cut(Rect.MinMaxRect(-5, 2, 5, 13), 4, 0x46242a, 0x71362b);
            art.Box(-2, 4, 2, 10, 0xffef93, 0xff982f);
            for (int side = -1; side <= 1; side += 2)
            {
                float x = side * 25;
                art.Box(x - 10, -31, x + 10, -7, 0xd9a26a, 0x885540);
                art.Face(0xbd6242, 0x702830, new(side * 13, 1), new(side * 32, 1),
                    new(side * 41, -11), new(side * 13, -11));
                art.Box(x - 4, -26, x + 4, -14, 0x491e23, 0x793422);
                art.Box(x - 2, -25, x + 2, -16, 0xffda73, 0xef7d29);
            }
            art.Face(0xffe0ab, 0xbd8254, new(-18, -32), new(-18, -9), new(0, 6), new(18, -9), new(18, -32));
            for (int side = -1; side <= 1; side += 2)
            {
                art.Face(0xffc97e, 0x8f482c, new(0, 9), new(side * 24, -10), new(side * 19, -14), new(0, 1));
            }
            art.Face(0x4d2927, 0x773226, new(-9, -32), new(-9, -18), new(-6, -13), new(0, -10),
                new(6, -13), new(9, -18), new(9, -32));
            art.Face(0xffef94, 0xd46b28, new(-6, -32), new(-6, -18), new(0, -13), new(6, -18), new(6, -32));
            art.Box(-1, -31, 1, -15, 0xbc5b28, 0x853724);
            art.Cut(Rect.MinMaxRect(-39, -37, 39, -30), 3, 0xffd787, 0x8d573b);
        }

        private static void DrawJewel(IconMesh art)
        {
            art.Face(0xffdf98, 0xbb6a36, new(-44, 11), new(-25, 32), new(25, 32), new(44, 11), new(0, -40));
            art.Face(0xffb3a5, 0xe23a5c, new(-38, 11), new(-23, 28), new(23, 28), new(38, 11));
            art.Solid(0xffdfbf, new(-38, 11), new(-23, 28), new(-16, 11));
            art.Solid(0xe5546b, new(-23, 28), new(-16, 11), new(0, 27));
            art.Solid(0xff9b95, new(-16, 11), new(0, 27), new(16, 11));
            art.Solid(0xb72d50, new(0, 27), new(16, 11), new(23, 28));
            art.Solid(0xfe737c, new(16, 11), new(23, 28), new(38, 11));
            art.Face(0xff747c, 0x941b40, new(-38, 11), new(-16, 11), new(0, -33));
            art.Face(0xf33d67, 0xae1c47, new(-16, 11), new(16, 11), new(0, -33));
            art.Face(0xb52451, 0x591831, new(16, 11), new(38, 11), new(0, -33));
            art.Solid(0xff9892, new(-16, 11), new(-11, 11), new(0, -33));
            art.Solid(0xffd7b6, new(-34, 11), new(16, 13), new(20, 10));
            art.Solid(0xfffae0, new(-23, 32), new(-20, 21), new(-23, 13), new(-26, 21));
            art.Solid(0xfffae0, new(-32, 21), new(-23, 24), new(-14, 21), new(-23, 18));
        }

        private static void DrawKnight(IconMesh art)
        {
            DrawShieldBase(art, 0x54747e, 0x182634);
            art.Face(0xd95949, 0x781f33, new(-18, 22), new(-11, 37), new(1, 42), new(14, 39),
                new(22, 30), new(8, 32), new(0, 20));
            art.Face(0xffac69, 0xc54238, new(-15, 27), new(-10, 37), new(1, 42), new(8, 40), new(-5, 34));
            art.Face(0xf6e6c6, 0x65818a, new(-20, 6), new(-16, 19), new(0, 27), new(16, 19), new(20, 6),
                new(15, -15), new(0, -26), new(-15, -15));
            art.Face(0xb5c5c6, 0x3c505e, new(0, 27), new(16, 19), new(20, 6), new(15, -15), new(0, -26));
            art.Face(0xfff7ce, 0xaebdb4, new(-16, 9), new(-13, 17), new(-5, 21), new(-9, 11));
            art.Face(0xffdc87, 0xb47137, new(-3, 24), new(0, 31), new(3, 24), new(2, 6), new(-2, 6));
            for (int side = -1; side <= 1; side += 2)
            {
                art.Solid(0x201a23, new(0, 5), new(side * 20, 9), new(side * 17, 1), new(0, -4));
                art.Face(0xffeca2, 0xb86c32, new(0, 8), new(side * 21, 12), new(side * 21, 8), new(0, 4));
                art.Solid(0x364554, new(side * 7, -5), new(side * 10, -4), new(side * 10, -13), new(side * 7, -16));
            }
            art.Face(0xffde8f, 0xb6773b, new(-3, 6), new(3, 6), new(2, -17), new(0, -23), new(-2, -17));
        }

        private void DrawExperience(VertexHelper mesh, Rect rect)
        {
            var art = new IconMesh(mesh, Vector2.zero, 1);
            float corner = Mathf.Min(9, rect.height * 0.25f, rect.width * 0.25f);
            art.Cut(Rect.MinMaxRect(rect.xMin, rect.yMin, rect.xMax, rect.yMax - 2), corner, 0x432b25, 0x171216);
            art.Cut(Rect.MinMaxRect(rect.xMin + 1, rect.yMin + 3, rect.xMax - 1, rect.yMax), corner, 0xebc184, 0x654132);

            Rect trough = Rect.MinMaxRect(rect.xMin + 5, rect.yMin + 7, rect.xMax - 5, rect.yMax - 5);
            art.Cut(trough, 4, 0x211820, 0x4c3836);
            float edge = Mathf.Lerp(trough.xMin, trough.xMax, _experienceFill);
            if (edge > trough.xMin)
            {
                float cap = Mathf.Min(4, (edge - trough.xMin) * 0.5f);
                art.Cut(Rect.MinMaxRect(trough.xMin, trough.yMin, edge, trough.yMax), cap, 0xf7cb83, 0x975534);
                if (edge - trough.xMin > 2 * cap)
                {
                    art.Box(trough.xMin + cap, trough.yMax - 3, edge - cap, trough.yMax - 1, 0xffe5b0, 0xe8a966);
                }
            }
        }
    }
}
#endif
