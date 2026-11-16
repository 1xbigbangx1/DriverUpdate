using System;

namespace DriverUpdate.Core.Compat
{
    /// <summary>
    /// Shims de string ausentes no net35. Substitui string.IsNullOrWhiteSpace
    /// nos pontos de codigo compartilhados entre os dois alvos.
    /// </summary>
    public static class CompatText
    {
        public static bool IsNullOrWhiteSpace(string value)
        {
            if (string.IsNullOrEmpty(value)) return true;

            for (int i = 0; i < value.Length; i++)
            {
                if (!char.IsWhiteSpace(value[i])) return false;
            }

            return true;
        }
    }
}
