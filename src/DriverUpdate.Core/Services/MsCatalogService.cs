using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using DriverUpdate.Core.Helpers;
using DriverUpdate.Core.Models;
using HtmlAgilityPack;

namespace DriverUpdate.Core.Services
{
    public class CatalogQueryResult
    {
        public bool Success { get; set; }
        public string ErrorMessage { get; set; }
        public List<CatalogDriverUpdate> Results { get; set; } = new List<CatalogDriverUpdate>();
    }

    public class MsCatalogService
    {
        private static readonly HttpClient HttpClient;
        private static readonly Regex UpdateIdRegex = new Regex(@"([a-f0-9]{8}-[a-f0-9]{4}-[a-f0-9]{4}-[a-f0-9]{4}-[a-f0-9]{12})", RegexOptions.IgnoreCase);
        private static readonly Regex CabUrlRegex = new Regex(@"https?://[a-zA-Z0-9\.\-]*windowsupdate\.com/[^'""\s<>]+\.cab", RegexOptions.IgnoreCase);

        // Cache em memória compartilhado por sessão para deduplicar HWIDs idênticos (ex: 16 núcleos de CPU, hubs USB, pontes PCI)
        private static readonly ConcurrentDictionary<string, CatalogQueryResult> QueryCache
            = new ConcurrentDictionary<string, CatalogQueryResult>(StringComparer.OrdinalIgnoreCase);

        // Fila e Circuit Breaker global para controle rigoroso de taxa (Anti-Throttling)
        private static readonly SemaphoreSlim QueryThrottleLock = new SemaphoreSlim(1, 1);
        private static DateTime _globalThrottleCooldownUntil = DateTime.MinValue;
        private static DateTime _lastRequestTime = DateTime.MinValue;
        private static readonly TimeSpan MinimumPacingInterval = TimeSpan.FromMilliseconds(1200);

        public static event Action<int> OnThrottleCooldown;
        public static event Action<int> OnThrottleTick;

        static MsCatalogService()
        {
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                ServicePointManager.DefaultConnectionLimit = 20;
            }
            catch { }

            var handler = new HttpClientHandler
            {
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
                UseCookies = false
            };

            HttpClient = new HttpClient(handler);
            HttpClient.Timeout = TimeSpan.FromSeconds(45);
            HttpClient.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/122.0.0.0 Safari/537.36");
            HttpClient.DefaultRequestHeaders.Accept.ParseAdd("text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8");
            HttpClient.DefaultRequestHeaders.AcceptLanguage.ParseAdd("pt-BR,pt;q=0.9,en-US;q=0.8,en;q=0.7");
        }

        /// <summary>
        /// Pesquisa no Microsoft Update Catalog pelo Hardware ID com cache de sessão,
        /// controle de vazão anti-throttling e retries com backoff exponencial.
        /// </summary>
        public async Task<CatalogQueryResult> SearchDriversAsync(string hardwareId, bool forceRefresh = false)
        {
            var queryResult = new CatalogQueryResult();
            string shortHwid = HardwareIdHelper.ShortenToVenDev(hardwareId);
            if (string.IsNullOrWhiteSpace(shortHwid))
            {
                queryResult.Success = true;
                return queryResult;
            }

            // 1. Verificação rápida em Cache (0ms e 0 tráfego de rede para dispositivos idênticos repetidos)
            if (!forceRefresh && QueryCache.TryGetValue(shortHwid, out var cached) && cached != null && cached.Success)
            {
                return cached;
            }

            string url = $"https://www.catalog.update.microsoft.com/Search.aspx?q={Uri.EscapeDataString(shortHwid)}";

            // 2. Fila sequencial controlada para proteger a conexão contra bloqueio de taxa do WAF da Microsoft
            await QueryThrottleLock.WaitAsync();
            try
            {
                // Double-checked locking após obter a trava
                if (!forceRefresh && QueryCache.TryGetValue(shortHwid, out var cachedInside) && cachedInside != null && cachedInside.Success)
                {
                    return cachedInside;
                }

                string lastError = null;
                const int maxAttempts = 3; // 1 tentativa inicial + até 2 tentativas após resfriamento completo

                for (int attempt = 1; attempt <= maxAttempts; attempt++)
                {
                    // Antes de qualquer disparo, garante que o cooldown global da Microsoft seja respeitado até o último segundo,
                    // emitindo notificações a cada 1 segundo para atualizar a UI em tempo real
                    while (DateTime.UtcNow < _globalThrottleCooldownUntil)
                    {
                        var remaining = _globalThrottleCooldownUntil - DateTime.UtcNow;
                        int secsLeft = (int)Math.Ceiling(remaining.TotalSeconds);
                        if (secsLeft <= 0) break;
                        OnThrottleTick?.Invoke(secsLeft);
                        await Task.Delay(1000);
                    }

                    // Pacing mínimo de cortesia entre requisições reais
                    var elapsed = DateTime.UtcNow - _lastRequestTime;
                    if (elapsed < MinimumPacingInterval)
                    {
                        await Task.Delay(MinimumPacingInterval - elapsed);
                    }

                    try
                    {
                        _lastRequestTime = DateTime.UtcNow;

                        // Usa ConnectionClose = true para fechar graciosamente o socket e NUNCA reutilizar conexões TCP
                        // 'mortas' ou congeladas pelo servidor após pausas longas ou resfriamento de 70s
                        string html;
                        using (var request = new HttpRequestMessage(HttpMethod.Get, url))
                        {
                            request.Headers.ConnectionClose = true;
                            using (var response = await HttpClient.SendAsync(request))
                            {
                                response.EnsureSuccessStatusCode();
                                html = await response.Content.ReadAsStringAsync();
                            }
                        }

                        bool hasMatchesTable = html.IndexOf("updateMatches", StringComparison.OrdinalIgnoreCase) >= 0;
                        bool hasNoResultsSpan = html.IndexOf("noResultText", StringComparison.OrdinalIgnoreCase) >= 0;

                        if (!hasMatchesTable && !hasNoResultsSpan)
                        {
                            // Servidor da Microsoft respondeu sob sobrecarga / throttling.
                            // ATIVA O COOLDOWN GLOBAL DE 70 SEGUNDOS DE SILÊNCIO TOTAL!
                            const int cooldownSeconds = 70;
                            _globalThrottleCooldownUntil = DateTime.UtcNow.AddSeconds(cooldownSeconds);
                            OnThrottleCooldown?.Invoke(cooldownSeconds);
                            OnThrottleTick?.Invoke(cooldownSeconds);
                            throw new InvalidOperationException($"O Catálogo da Microsoft respondeu com sobrecarga. Resfriamento ativo por {cooldownSeconds}s.");
                        }

                        queryResult.Results = ParseCatalogHtml(html);
                        queryResult.Success = true;

                        // Salva no cache da sessão
                        QueryCache[shortHwid] = queryResult;
                        return queryResult;
                    }
                    catch (TaskCanceledException)
                    {
                        lastError = "Timeout na conexão com o Catálogo da Microsoft";
                    }
                    catch (HttpRequestException ex)
                    {
                        lastError = $"Erro de rede: {ex.Message}";
                    }
                    catch (Exception ex)
                    {
                        lastError = ex.Message;
                    }

                    if (attempt < maxAttempts)
                    {
                        // Pausa breve antes do próximo loop (que entrará no cooldown se tiver sido ativado)
                        await Task.Delay(1500);
                    }
                }

                queryResult.Success = false;
                queryResult.ErrorMessage = lastError ?? "Falha ao consultar Catálogo da Microsoft";
                return queryResult;
            }
            finally
            {
                QueryThrottleLock.Release();
            }
        }

        private List<CatalogDriverUpdate> ParseCatalogHtml(string html)
        {
            var results = new List<CatalogDriverUpdate>();
            var doc = new HtmlDocument();
            doc.LoadHtml(html);

            // Tabela oficial do catálogo: id="ctl00_catalogBody_updateMatches"
            var rows = doc.DocumentNode.SelectNodes("//table[contains(@id, 'updateMatches')]//tr");
            if (rows == null || rows.Count == 0)
            {
                rows = doc.DocumentNode.SelectNodes("//tr[contains(@id, '_R') or contains(@id, '_r')]");
            }

            if (rows == null) return results;

            foreach (var row in rows)
            {
                if (row.Id.IndexOf("header", StringComparison.OrdinalIgnoreCase) >= 0) continue;

                var cells = row.SelectNodes("td");
                if (cells == null || cells.Count < 7) continue;

                string title = HtmlEntity.DeEntitize(cells[1].InnerText.Trim());
                string products = HtmlEntity.DeEntitize(cells[2].InnerText.Trim());
                string classification = HtmlEntity.DeEntitize(cells[3].InnerText.Trim());
                string lastUpdatedStr = HtmlEntity.DeEntitize(cells[4].InnerText.Trim());
                string version = HtmlEntity.DeEntitize(cells[5].InnerText.Trim());
                string size = HtmlEntity.DeEntitize(cells[6].InnerText.Trim());

                if (classification.IndexOf("Driver", StringComparison.OrdinalIgnoreCase) < 0)
                    continue;

                if (!OSInfoHelper.IsCompatibleWithCurrentOS(products))
                    continue;

                if (string.IsNullOrWhiteSpace(version) || version.Equals("n/a", StringComparison.OrdinalIgnoreCase))
                {
                    version = ExtractVersionFromTitle(title);
                }

                string updateId = "";
                var link = cells[1].SelectSingleNode(".//a") ?? cells[cells.Count - 1].SelectSingleNode(".//input");
                if (link != null)
                {
                    string actionStr = link.GetAttributeValue("onclick", "") + link.GetAttributeValue("id", "") + link.GetAttributeValue("href", "");
                    var m = UpdateIdRegex.Match(actionStr);
                    if (m.Success) updateId = m.Value;
                }

                DateTime? lastUpdated = ParseCatalogDate(lastUpdatedStr);

                results.Add(new CatalogDriverUpdate
                {
                    Title = title,
                    Company = ExtractCompany(title),
                    Version = version,
                    Date = lastUpdated,
                    Size = size,
                    Classification = classification,
                    SupportedProducts = products,
                    UpdateId = updateId
                });
            }

            return results;
        }

        /// <summary>
        /// Obtém a URL direta de download do arquivo .cab associado ao UpdateId.
        /// </summary>
        public async Task<string> ResolveDownloadUrlAsync(string updateId)
        {
            if (string.IsNullOrWhiteSpace(updateId)) return null;

            string dialogUrl = "https://www.catalog.update.microsoft.com/DownloadDialog.aspx";
            var postData = new FormUrlEncodedContent(new[]
            {
                new KeyValuePair<string, string>("updateIDs", $"[{{\"size\":0,\"languages\":\"\",\"uidInfo\":\"{updateId}\",\"updateID\":\"{updateId}\"}}]"),
                new KeyValuePair<string, string>("updateIDsChanged", updateId)
            });

            try
            {
                string responseHtml;
                using (var request = new HttpRequestMessage(HttpMethod.Post, dialogUrl))
                {
                    request.Content = postData;
                    request.Headers.ConnectionClose = true;
                    using (var response = await HttpClient.SendAsync(request))
                    {
                        response.EnsureSuccessStatusCode();
                        responseHtml = await response.Content.ReadAsStringAsync();
                    }
                }

                var match = CabUrlRegex.Match(responseHtml);
                if (match.Success)
                {
                    return match.Value;
                }

                // Fallback para qualquer link .cab presente no diálogo de download
                var fallbackMatch = Regex.Match(responseHtml, @"https?://[^'""\s<>]+\.cab", RegexOptions.IgnoreCase);
                if (fallbackMatch.Success)
                {
                    return fallbackMatch.Value;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Erro ao resolver URL de download para {updateId}: {ex.Message}");
            }

            return null;
        }

        private static DateTime? ParseCatalogDate(string dateStr)
        {
            if (string.IsNullOrWhiteSpace(dateStr)) return null;

            string[] formats = new[]
            {
                "M/d/yyyy", "MM/dd/yyyy", "d/M/yyyy", "dd/MM/yyyy",
                "yyyy-MM-dd", "M/d/yy", "d/M/yy", "yyyy/MM/dd"
            };

            if (DateTime.TryParseExact(dateStr.Trim(), formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dtExact))
            {
                return dtExact;
            }

            if (DateTime.TryParse(dateStr, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dtInv))
            {
                return dtInv;
            }

            if (DateTime.TryParse(dateStr, CultureInfo.CurrentCulture, DateTimeStyles.None, out var dtCurr))
            {
                return dtCurr;
            }

            return null;
        }

        private static string ExtractCompany(string title)
        {
            var parts = title.Split(new[] { " - " }, StringSplitOptions.None);
            return parts.Length > 0 ? parts[0].Trim() : "";
        }

        private static string ExtractVersionFromTitle(string title)
        {
            if (string.IsNullOrWhiteSpace(title)) return "n/a";

            var parts = title.Split(new[] { " - " }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = parts.Length - 1; i >= 0; i--)
            {
                var part = parts[i].Trim();
                var matchSuffix = Regex.Match(part, @"^v?(\d+(\.\d+){1,4})$");
                if (matchSuffix.Success)
                {
                    return matchSuffix.Groups[1].Value;
                }
            }

            var multiBlockMatch = Regex.Match(title, @"\b(\d+\.\d+\.\d+(\.\d+)?)\b");
            if (multiBlockMatch.Success)
            {
                return multiBlockMatch.Value;
            }

            return "n/a";
        }
    }
}
