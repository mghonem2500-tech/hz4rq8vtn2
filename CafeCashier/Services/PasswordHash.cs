using System;
using System.Security.Cryptography;
using System.Text;

namespace CafeCashier.Services
{
    /// <summary>
    /// The shop's passwords, kept as PBKDF2-HMAC-SHA256 with a salt of their own. Nothing in the
    /// program ever needs the password back, so nothing keeps it: a row holds the salt, the hash and
    /// the iteration count, and a login derives the same key again and compares.
    /// </summary>
    public static class PasswordHash
    {
        /// <summary>Short enough for a till, long enough that a blank or a single digit is refused.</summary>
        public const int MinLength = 4;

        public const int DefaultIterations = 120000;

        /// <summary>Null when the password is acceptable, otherwise the sentence to show.</summary>
        public static string Problem(string password)
        {
            var text = (password ?? "").Trim();
            if (text.Length == 0) return "الرقم السري مطلوب. البرنامج لا يقبل حساباً بدون رقم سري.";
            if (text.Length < MinLength) return "الرقم السري قصير: أقل طول " + MinLength + " خانات.";
            return null;
        }

        public static void Create(string password, out string hash, out string salt, out int iterations)
        {
            iterations = DefaultIterations;
            var saltBytes = new byte[16];
            using (var random = RandomNumberGenerator.Create()) random.GetBytes(saltBytes);
            salt = Convert.ToBase64String(saltBytes);
            hash = Derive(password, saltBytes, iterations);
        }

        public static bool Verify(string password, string hash, string salt, int iterations)
        {
            if (string.IsNullOrEmpty(hash) || string.IsNullOrEmpty(salt)) return false;
            if (string.IsNullOrWhiteSpace(password)) return false;
            byte[] saltBytes;
            try { saltBytes = Convert.FromBase64String(salt); }
            catch { return false; }
            if (iterations <= 0) iterations = DefaultIterations;
            return Same(Derive(password, saltBytes, iterations), hash);
        }

        private static string Derive(string password, byte[] salt, int iterations)
        {
            using (var kdf = new Rfc2898DeriveBytes(password ?? "", salt, iterations, HashAlgorithmName.SHA256))
                return Convert.ToBase64String(kdf.GetBytes(32));
        }

        /// <summary>Compares without stopping at the first difference, so timing says nothing.</summary>
        private static bool Same(string leftText, string rightText)
        {
            var left = Encoding.UTF8.GetBytes(leftText ?? "");
            var right = Encoding.UTF8.GetBytes(rightText ?? "");
            var difference = left.Length ^ right.Length;
            for (var i = 0; i < left.Length && i < right.Length; i++) difference |= left[i] ^ right[i];
            return difference == 0;
        }
    }
}
