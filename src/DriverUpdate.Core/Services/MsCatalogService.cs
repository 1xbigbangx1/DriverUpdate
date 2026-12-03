using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using DriverUpdate.Core.Compat;
using DriverUpdate.Core.Helpers;
using DriverUpdate.Core.Models;
using DriverUpdate.Core.Services.Http;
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

        /// <summary>
        /// Transporte ativo (Schannel ou fallback gerenciado). Resolvido uma unica vez e
        /// compartilhado, porque a criacao envolve uma sonda de handshake TLS.
        /// </summary>
        private static IHttpTransport Transport
        {
            get { return HttpTransportFactory.Shared; }
        }

        /// <summary>
        /// Pesquisa no Microsoft Update Catalog pelo Hardware ID (priorizando SUBSYS exato do OEM e caindo para VEN&amp;DEV se não houver resultados),
        /// com cache de sessão, controle de vazão anti-throttling e retries.
        /// </summary>
        public async Task<CatalogQueryResult> SearchDriversAsync(string hardwareId, bool forceRefresh = false, bool allowVenDevFallback = true)
        {
            string shortHwid = HardwareIdHelper.ShortenToVenDev(hardwareId);
            if (CompatText.IsNullOrWhiteSpace(shortHwid))
            {
                return new CatalogQueryResult { Success = true };
            }

            string subsysHwid = HardwareIdHelper.ShortenToSubsys(hardwareId);
            if (!CompatText.IsNullOrWhiteSpace(subsysHwid) &&
                !subsysHwid.Equals(shortHwid, StringComparison.OrdinalIgnoreCase))
            {
                var subsysResult = await SearchByExactQueryAsync(subsysHwid, forceRefresh);
                if (!allowVenDevFallback || !subsysResult.Success || (subsysResult.Results != null && subsysResult.Results.Count > 0))
                {
                    return subsysResult;
                }
            }

            return await SearchByExactQueryAsync(shortHwid, forceRefresh);
        }

        private async Task<CatalogQueryResult> SearchByExactQueryAsync(string queryHwid, bool forceRefresh)
        {
            var queryResult = new CatalogQueryResult();

            // 1. Verificação rápida em Cache (0ms e 0 tráfego de rede para dispositivos idênticos repetidos)
            if (!forceRefresh && QueryCache.TryGetValue(queryHwid, out var cached) && cached != null && cached.Success)
            {
                return cached;
            }

            string url = $"https://www.catalog.update.microsoft.com/Search.aspx?q={Uri.EscapeDataString(queryHwid)}";

            // 2. Fila sequencial controlada para proteger a conexão contra bloqueio de taxa do WAF da Microsoft
            await CompatTask.WaitAsync(QueryThrottleLock);
            try
            {
                // Double-checked locking após obter a trava
                if (!forceRefresh && QueryCache.TryGetValue(queryHwid, out var cachedInside) && cachedInside != null && cachedInside.Success)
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
                        await CompatTask.Delay(1000);
                    }

                    // Pacing mínimo de cortesia entre requisições reais
                    var elapsed = DateTime.UtcNow - _lastRequestTime;
                    if (elapsed < MinimumPacingInterval)
                    {
                        await CompatTask.Delay(MinimumPacingInterval - elapsed);
                    }

                    try
                    {
                        _lastRequestTime = DateTime.UtcNow;

                        // Conexao sempre fechada (Connection: close) para nao reutilizar sockets TCP
                        // 'mortos' ou congelados pelo servidor apos pausas longas ou resfriamento de 70s
                        HttpResult result = await Transport.GetStringAsync(url, CancellationToken.None);
                        if (!result.IsSuccess)
                        {
                            throw new InvalidOperationException(string.Format(
                                CultureInfo.InvariantCulture,
                                "Catalogo respondeu HTTP {0}",
                                result.StatusCode));
                        }

                        string html = result.Body ?? string.Empty;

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
                        QueryCache[queryHwid] = queryResult;
                        return queryResult;
                    }
                    catch (OperationCanceledException)
                    {
                        lastError = "Timeout na conexão com o Catálogo da Microsoft";
                    }
                    catch (Exception ex)
                    {
                        lastError = $"Erro de rede: {ex.Message}";

                        // Falha de handshake TLS no transporte nativo: troca para o fallback
                        // gerenciado e tenta de novo imediatamente (o loop externo repete).
                        if (IsTlsFailure(ex) && !HttpTransportFactory.IsUsingManagedFallback)
                        {
                            HttpTransportFactory.ForceManagedFallback("Falha de TLS em SearchDriversAsync: " + ex.Message);
                        }
                    }

                    if (attempt < maxAttempts)
                    {
                        // Pausa breve antes do próximo loop (que entrará no cooldown se tiver sido ativado)
                        await CompatTask.Delay(1500);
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

        /// <summary>
        /// Converte o HTML de resultados do Catalogo em objetos. Puro (sem I/O) para ser testavel.
        /// </summary>
        public static List<CatalogDriverUpdate> ParseCatalogHtml(string html)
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

                if (CompatText.IsNullOrWhiteSpace(version) || version.Equals("n/a", StringComparison.OrdinalIgnoreCase))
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
        /// <summary>
        /// Extrai a URL do .cab do HTML do DownloadDialog. Puro (sem I/O) para ser testavel.
        /// Aceita qualquer subdominio de windowsupdate.com, incluindo catalog.s.download.
        /// </summary>
        public static string ExtractCabUrl(string responseHtml)
        {
            if (CompatText.IsNullOrWhiteSpace(responseHtml)) return null;

            var match = CabUrlRegex.Match(responseHtml);
            if (match.Success) return match.Value;

            // Fallback para qualquer link .cab presente no dialogo de download
            var fallbackMatch = Regex.Match(responseHtml, @"https?://[^'""\s<>]+\.cab", RegexOptions.IgnoreCase);
            return fallbackMatch.Success ? fallbackMatch.Value : null;
        }

        public async Task<string> ResolveDownloadUrlAsync(string updateId)
        {
            if (CompatText.IsNullOrWhiteSpace(updateId)) return null;

            string dialogUrl = "https://www.catalog.update.microsoft.com/DownloadDialog.aspx";
            string updateIdsJson = string.Format(
                CultureInfo.InvariantCulture,
                "[{{\"size\":0,\"languages\":\"\",\"uidInfo\":\"{0}\",\"updateID\":\"{0}\"}}]",
                updateId);

            string formBody =
                "updateIDs=" + Uri.EscapeDataString(updateIdsJson) +
                "&updateIDsChanged=" + Uri.EscapeDataString(updateId);

            try
            {
                HttpResult result = await Transport.PostFormAsync(dialogUrl, formBody, CancellationToken.None);
                if (!result.IsSuccess)
                {
                    System.Diagnostics.Debug.WriteLine(
                        $"DownloadDialog respondeu HTTP {result.StatusCode} para {updateId}");
                    return null;
                }

                string responseHtml = result.Body ?? string.Empty;

                string cabUrl = ExtractCabUrl(responseHtml);
                if (!CompatText.IsNullOrWhiteSpace(cabUrl))
                {
                    return cabUrl;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Erro ao resolver URL de download para {updateId}: {ex.Message}");

                if (IsTlsFailure(ex) && !HttpTransportFactory.IsUsingManagedFallback)
                {
                    HttpTransportFactory.ForceManagedFallback("Falha de TLS em ResolveDownloadUrlAsync: " + ex.Message);
                }
            }

            return null;
        }

        /// <summary>
        /// Identifica falhas de handshake/certificado, que justificam trocar o transporte
        /// nativo pelo fallback gerenciado. Timeouts e erros de DNS nao entram aqui.
        /// </summary>
        private static bool IsTlsFailure(Exception ex)
        {
            for (Exception current = ex; current != null; current = current.InnerException)
            {
                string typeName = current.GetType().FullName ?? string.Empty;
                if (typeName.IndexOf("AuthenticationException", StringComparison.Ordinal) >= 0)
                {
                    return true;
                }

                string message = current.Message ?? string.Empty;
                if (message.IndexOf("SSL", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    message.IndexOf("TLS", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    message.IndexOf("certificate", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    message.IndexOf("confiavel", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }

            return false;
        }

        private static DateTime? ParseCatalogDate(string dateStr)
        {
            if (CompatText.IsNullOrWhiteSpace(dateStr)) return null;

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
            if (CompatText.IsNullOrWhiteSpace(title)) return "n/a";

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
