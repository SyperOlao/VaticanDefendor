using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace VaticanDefendor
{
    public static class InfernalCircles
    {
        public const int CirclesPerCycle = 100;

        public static int Circle(int stage)
        {
            return (stage - 1) % CirclesPerCycle + 1;
        }

        public static int Cycle(int stage)
        {
            return (stage - 1) / CirclesPerCycle + 1;
        }

        public static int Seed(Guid account, int stage)
        {
            using var hash = SHA256.Create();
            byte[] digest = hash.ComputeHash(Encoding.ASCII.GetBytes(
                account.ToString("D") + ":" + stage.ToString(CultureInfo.InvariantCulture)));
            return (digest[0] | digest[1] << 8 | digest[2] << 16 | (digest[3] & 127) << 24) | 1;
        }
    }
}
