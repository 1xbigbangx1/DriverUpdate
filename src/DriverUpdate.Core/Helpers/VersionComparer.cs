using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using DriverUpdate.Core.Compat;

namespace DriverUpdate.Core.Helpers
{
    public class VersionComparer : IComparer<string>
    {
        private static readonly Regex VersionPattern = new Regex(@"\b(\d+(\.\d+)+)\b");
        private static readonly DateTime WindowsGenericDriverDate = new DateTime(2006, 6, 21);

        public int Compare(string x, string y)
        {
            var parsedX = TryParseDriverVersion(x);
            var parsedY = TryParseDriverVersion(y);

            if (parsedX != null && parsedY != null)
            {
                return CompareVersions(parsedX, parsedY);
            }

            if (parsedX != null) return 1;
            if (parsedY != null) return -1;

            return string.Compare(x, y, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Determina se um candidato do Catálogo representa uma atualização real para o driver instalado,
        /// seguindo o algoritmo do SetupAPI do Windows (Data tem prioridade sobre versão para evitar pegadinha dos drivers genéricos de 2006).
        /// </summary>
        public static bool IsNewer(string candidateVersion, DateTime? candidateDate,
                                  string currentVersion, DateTime? currentDate,
                                  string currentManufacturer = "",
                                  string candidateCompany = "")
        {
            var candVer = TryParseDriverVersion(candidateVersion);
            var currVer = TryParseDriverVersion(currentVersion);

            // Regra Anti-Downgrade de SO da Microsoft:
            // Se o driver atual é nativo do Windows 10/11 (10.0.x)
            // e o candidato é um pacote legado da Microsoft para Windows Vista/7/8/8.1 (6.0.x a 6.3.x, ex: 6.3.9600.4),
            // NUNCA substitui o driver nativo do SO!
            if (currVer != null && candVer != null && currVer.Length >= 2 && candVer.Length >= 2)
            {
                if (currVer[0] == 10 && currVer[1] == 0 &&
                    candVer[0] == 6 && candVer[1] <= 3 &&
                    (CompatText.IsNullOrWhiteSpace(candidateCompany) || candidateCompany.IndexOf("Microsoft", StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    return false;
                }
            }

            bool isGenericWindowsDriver = false;

            // 1. Detecta se o driver instalado é o genérico padrão da Microsoft (data fixa em 21/06/2006)
            if (currentDate.HasValue && currentDate.Value.Date == WindowsGenericDriverDate.Date)
            {
                isGenericWindowsDriver = true;
            }
            else if (!CompatText.IsNullOrWhiteSpace(currentManufacturer) &&
                     (currentManufacturer.IndexOf("Microsoft", StringComparison.OrdinalIgnoreCase) >= 0 ||
                      currentManufacturer.IndexOf("Standard", StringComparison.OrdinalIgnoreCase) >= 0 ||
                      currentManufacturer.IndexOf("Padrão", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                if (currentDate.HasValue && currentDate.Value.Year <= 2006)
                {
                    isGenericWindowsDriver = true;
                }
            }

            // Se o atual for o genérico da Microsoft de 2006 e o candidato tiver data mais recente, é atualização garantida!
            if (isGenericWindowsDriver && candidateDate.HasValue && candidateDate.Value > WindowsGenericDriverDate)
            {
                return true;
            }

            // 2. Critério Primário: Comparação por Data (quando ambas estão disponíveis)
            if (candidateDate.HasValue && currentDate.HasValue)
            {
                // Se a data do candidato é posterior em pelo menos 1 dia
                if (candidateDate.Value.Date > currentDate.Value.Date)
                {
                    return true;
                }
                // Se a data instalada é posterior em pelo menos 1 dia, o instalado é mais recente
                if (currentDate.Value.Date > candidateDate.Value.Date)
                {
                    return false;
                }
                // Se as datas são idênticas no mesmo dia, desempata pela versão numérica
            }

            // 3. Critério Secundário: Comparação Numérica de Versões (quando as datas são idênticas ou uma é nula)
            if (candVer != null && currVer != null)
            {
                int cmp = CompareVersions(candVer, currVer);
                if (cmp > 0) return true;
                if (cmp < 0) return false;
            }

            // 4. Se a versão do candidato existe e a instalada não, ou vice-versa
            if (candVer != null && currVer == null) return true;
            if (candidateDate.HasValue && !currentDate.HasValue) return true;

            return false;
        }

        public static int[] TryParseDriverVersion(string versionStr)
        {
            if (CompatText.IsNullOrWhiteSpace(versionStr)) return null;

            var match = VersionPattern.Match(versionStr);
            if (!match.Success) return null;

            string clean = match.Groups[1].Value;
            var parts = clean.Split('.');
            var result = new List<int>();

            foreach (var part in parts)
            {
                if (int.TryParse(part, out int val))
                {
                    result.Add(val);
                }
                else
                {
                    break;
                }
            }

            return result.Count > 0 ? result.ToArray() : null;
        }

        private static int CompareVersions(int[] v1, int[] v2)
        {
            int maxLen = Math.Max(v1.Length, v2.Length);
            for (int i = 0; i < maxLen; i++)
            {
                int p1 = i < v1.Length ? v1[i] : 0;
                int p2 = i < v2.Length ? v2[i] : 0;

                if (p1 > p2) return 1;
                if (p1 < p2) return -1;
            }
            return 0;
        }
    }
}
