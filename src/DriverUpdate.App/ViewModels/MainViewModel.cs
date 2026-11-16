using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using DriverUpdate.Core.Compat;
using DriverUpdate.Core.Helpers;
using DriverUpdate.Core.Models;
using DriverUpdate.Core.Services;

namespace DriverUpdate.App.ViewModels
{
    public class MainViewModel : INotifyPropertyChanged
    {
        private readonly MsCatalogService _catalogService = new MsCatalogService();
        private InstalledDriver _selectedDriver;
        private string _statusText = "Pronto. Clique em 'Escanear Drivers' para iniciar.";
        private bool _isBusy;
        private int _progressPercent;
        private bool _isProgressIndeterminate;
        private string _searchText = "";
        private bool _allSelected = true;
        private CancellationTokenSource _cts;

        public ObservableCollection<InstalledDriver> Drivers { get; } = new ObservableCollection<InstalledDriver>();
        public ICollectionView FilteredDrivers { get; }

        public string OSInfoDisplay => $"{OSInfoHelper.GetOSFriendlyName()} ({OSInfoHelper.Architecture})";

        public int AvailableUpdatesCount => Drivers.Count(d => d.Status == DriverStatus.UpdateAvailable);
        public int SelectedUpdatesCount => Drivers.Count(d => d.IsSelected && d.Status == DriverStatus.UpdateAvailable);

        public bool HasSelectedUpdates => SelectedUpdatesCount > 0;

        public bool AllSelected
        {
            get => _allSelected;
            set
            {
                if (_allSelected != value)
                {
                    _allSelected = value;
                    OnPropertyChanged();

                    foreach (var d in Drivers.Where(x => x.CanSelectForUpdate))
                    {
                        d.IsSelected = _allSelected;
                    }
                    OnPropertyChanged(nameof(SelectedUpdatesCount));
                    OnPropertyChanged(nameof(HasSelectedUpdates));
                }
            }
        }

        public InstalledDriver SelectedDriver
        {
            get => _selectedDriver;
            set
            {
                if (_selectedDriver != value)
                {
                    _selectedDriver = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(HasSelectedDriver));
                    OnPropertyChanged(nameof(SelectedDriverDetails));
                }
            }
        }

        public bool HasSelectedDriver => SelectedDriver != null;

        public string SelectedDriverDetails
        {
            get
            {
                if (SelectedDriver == null) return string.Empty;
                var sb = new System.Text.StringBuilder();
                sb.AppendLine($"Dispositivo: {SelectedDriver.DeviceName}");
                sb.AppendLine($"Categoria: {SelectedDriver.CategoryIcon} {SelectedDriver.CategoryName}");
                sb.AppendLine($"Fabricante: {SelectedDriver.Manufacturer}");
                sb.AppendLine($"Versão Instalada: {SelectedDriver.DriverVersion} (Data: {SelectedDriver.DriverDate:dd/MM/yyyy})");
                sb.AppendLine($"INF: {SelectedDriver.InfName}");
                sb.AppendLine($"Hardware ID Principal: {SelectedDriver.PrimaryHardwareId}");
                sb.AppendLine($"Hardware ID Curto (Busca): {SelectedDriver.ShortHardwareId}");
                if (SelectedDriver.AvailableUpdate != null)
                {
                    sb.AppendLine();
                    sb.AppendLine("--- ATUALIZAÇÃO ENCONTRADA NO MICROSOFT UPDATE CATALOG ---");
                    sb.AppendLine($"Título: {SelectedDriver.AvailableUpdate.Title}");
                    sb.AppendLine($"Nova Versão: {SelectedDriver.AvailableUpdate.Version} (Data: {SelectedDriver.AvailableUpdate.Date:dd/MM/yyyy})");
                    sb.AppendLine($"Tamanho: {SelectedDriver.AvailableUpdate.Size}");
                    sb.AppendLine($"Produtos Suportados: {SelectedDriver.AvailableUpdate.SupportedProducts}");
                }
                return sb.ToString();
            }
        }

        public string StatusText
        {
            get => _statusText;
            set
            {
                if (_statusText != value)
                {
                    _statusText = value;
                    OnPropertyChanged();
                }
            }
        }

        public bool IsBusy
        {
            get => _isBusy;
            set
            {
                if (_isBusy != value)
                {
                    _isBusy = value;
                    OnPropertyChanged();
                }
            }
        }

        public int ProgressPercent
        {
            get => _progressPercent;
            set
            {
                if (_progressPercent != value)
                {
                    _progressPercent = value;
                    OnPropertyChanged();
                }
            }
        }

        public bool IsProgressIndeterminate
        {
            get => _isProgressIndeterminate;
            set
            {
                if (_isProgressIndeterminate != value)
                {
                    _isProgressIndeterminate = value;
                    OnPropertyChanged();
                }
            }
        }

        public string SearchText
        {
            get => _searchText;
            set
            {
                if (_searchText != value)
                {
                    _searchText = value;
                    OnPropertyChanged();
                    FilteredDrivers.Refresh();
                }
            }
        }

        // Comandos
        public ICommand ScanDriversCommand { get; }
        public ICommand CheckUpdatesCommand { get; }
        public ICommand CheckSingleDriverCommand { get; }
        public ICommand DownloadAndInstallCommand { get; }
        public ICommand UpdateAllSelectedCommand { get; }
        public ICommand OpenDriverPackCommand { get; }
        public ICommand InstallFromFolderCommand { get; }
        public ICommand CancelCommand { get; }

        public MainViewModel()
        {
            FilteredDrivers = CollectionViewSource.GetDefaultView(Drivers);
            FilteredDrivers.Filter = FilterDriver;

            // Agrupa visualmente pelas Categorias amigáveis iguaizinhas ao Gerenciador de Dispositivos!
            FilteredDrivers.GroupDescriptions.Add(new PropertyGroupDescription(nameof(InstalledDriver.CategoryName)));

            ScanDriversCommand = new RelayCommand(async () => await ScanDriversAsync(), () => !IsBusy);
            CheckUpdatesCommand = new RelayCommand(async () => await CheckUpdatesAsync(), () => !IsBusy && Drivers.Count > 0);
            CheckSingleDriverCommand = new RelayCommand(async () => await CheckSingleDriverAsync(SelectedDriver), () => !IsBusy && SelectedDriver != null);
            DownloadAndInstallCommand = new RelayCommand(async () => await DownloadAndInstallSelectedAsync(), () => !IsBusy && SelectedDriver?.AvailableUpdate != null);
            UpdateAllSelectedCommand = new RelayCommand(async () => await UpdateAllSelectedAsync(), () => !IsBusy && HasSelectedUpdates);
            OpenDriverPackCommand = new RelayCommand(OpenDriverPackForSelected, () => SelectedDriver != null && !string.IsNullOrEmpty(SelectedDriver.PrimaryHardwareId));
            InstallFromFolderCommand = new RelayCommand(async () => await InstallFromFolderAsync(), () => !IsBusy);
            CancelCommand = new RelayCommand(CancelCurrentOperation, () => IsBusy);

            // Notifica o usuário na barra de status a cada segundo durante o cooldown global
            MsCatalogService.OnThrottleTick += seconds =>
            {
                Application.Current?.Dispatcher?.Invoke(() =>
                {
                    StatusText = $"Catálogo da Microsoft sobrecarregado. Resfriando conexão (aguardando {seconds}s)...";
                });
            };
        }

        private bool FilterDriver(object obj)
        {
            if (CompatText.IsNullOrWhiteSpace(SearchText)) return true;
            if (obj is InstalledDriver d)
            {
                return (d.DeviceName?.IndexOf(SearchText, StringComparison.OrdinalIgnoreCase) >= 0) ||
                       (d.Manufacturer?.IndexOf(SearchText, StringComparison.OrdinalIgnoreCase) >= 0) ||
                       (d.CategoryName?.IndexOf(SearchText, StringComparison.OrdinalIgnoreCase) >= 0) ||
                       (d.PrimaryHardwareId?.IndexOf(SearchText, StringComparison.OrdinalIgnoreCase) >= 0);
            }
            return false;
        }

        public async Task ScanDriversAsync()
        {
            IsBusy = true;
            IsProgressIndeterminate = true;
            StatusText = "Escaneando dispositivos e drivers instalados...";

            try
            {
                App.Log("Iniciando DriverEnumerator.GetInstalledDriversAsync...");
                var list = await DriverEnumerator.GetInstalledDriversAsync();
                App.Log($"DriverEnumerator retornou {list.Count} itens. Atualizando coleção na UI...");

                Application.Current.Dispatcher.Invoke(() =>
                {
                    Drivers.Clear();
                    foreach (var item in list)
                    {
                        // Identifica dispositivos de infraestrutura de Kernel/HAL e define status inicial amigável
                        if (DevicePriorityHelper.IsKernelHalInfrastructure(item))
                        {
                            item.Status = DriverStatus.UpToDate;
                            item.StatusMessage = "Driver nativo do sistema (Kernel/HAL)";
                            item.IsSelected = false;
                        }

                        item.PropertyChanged += (s, e) =>
                        {
                            if (e.PropertyName == nameof(InstalledDriver.IsSelected) ||
                                e.PropertyName == nameof(InstalledDriver.Status))
                            {
                                OnPropertyChanged(nameof(SelectedUpdatesCount));
                                OnPropertyChanged(nameof(AvailableUpdatesCount));
                                OnPropertyChanged(nameof(HasSelectedUpdates));
                            }
                        };
                        Drivers.Add(item);
                    }
                });

                StatusText = $"{Drivers.Count} dispositivos com drivers detectados.";
                App.Log($"ScanDriversAsync concluído com sucesso. Total na coleção: {Drivers.Count}");
            }
            catch (Exception ex)
            {
                App.Log($"Erro no ScanDriversAsync: {ex}");
                StatusText = $"Erro ao escanear drivers: {ex.Message}";
                MessageBox.Show($"Falha ao listar drivers: {ex.Message}", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                IsBusy = false;
                IsProgressIndeterminate = false;
                OnPropertyChanged(nameof(SelectedDriverDetails));
                OnPropertyChanged(nameof(AvailableUpdatesCount));
                OnPropertyChanged(nameof(SelectedUpdatesCount));
                OnPropertyChanged(nameof(HasSelectedUpdates));
            }
        }

        public async Task CheckUpdatesAsync()
        {
            if (Drivers.Count == 0) return;

            IsBusy = true;
            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            ProgressPercent = 0;
            IsProgressIndeterminate = false;

            // 1. Marca imediatamente dispositivos nativos do Kernel/HAL como atualizados (isentos de rede)
            foreach (var driver in Drivers)
            {
                if (DevicePriorityHelper.IsKernelHalInfrastructure(driver))
                {
                    driver.Status = DriverStatus.UpToDate;
                    driver.StatusMessage = "Driver nativo do sistema (Kernel/HAL)";
                    driver.IsSelected = false;
                }
            }

            // 2. Filtra apenas os dispositivos de hardware reais e ordena por Prioridade Estrita!
            //    (GPU, Placa de Rede, Placa de Som e Armazenamento são verificados primeiro)
            var driversToQuery = Drivers
                .Where(d => !DevicePriorityHelper.IsKernelHalInfrastructure(d))
                .OrderBy(d => (int)DevicePriorityHelper.GetScanPriority(d))
                .ToList();

            int totalToQuery = driversToQuery.Count;
            int done = 0;
            int itemsInCurrentBatch = 0;

            StatusText = $"Verificando atualizações prioritárias para {totalToQuery} dispositivos de hardware...";

            // 3. Execução em lotes de 10 itens com pausa de 20s e re-tentativa rigorosa do dispositivo bloqueado
            foreach (var driver in driversToQuery)
            {
                if (token.IsCancellationRequested) break;

                // Loop de re-tentativa dedicado para o dispositivo: NUNCA pula o dispositivo que deu erro/bloqueio!
                const int maxDeviceRetries = 2;
                int deviceRetry = 0;

                while (true)
                {
                    if (token.IsCancellationRequested) break;

                    driver.Status = DriverStatus.Checking;
                    try
                    {
                        await CheckDriverInternalAsync(driver, forceRefresh: deviceRetry > 0);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    catch (Exception ex)
                    {
                        driver.Status = DriverStatus.Error;
                        driver.StatusMessage = ex.Message;
                    }

                    // Se obteve resposta legítima (Atualização, Atualizado ou Não Encontrado), sucesso!
                    if (driver.Status != DriverStatus.Error)
                    {
                        break;
                    }

                    // Se ocorreu erro de timeout ou sobrecarga do Catálogo, tenta novamente O MESMO dispositivo
                    if (deviceRetry < maxDeviceRetries)
                    {
                        deviceRetry++;
                        App.Log($"[RETRY] Dispositivo '{driver.DeviceName}' falhou ({driver.StatusMessage}). Tentando novamente ({deviceRetry}/{maxDeviceRetries})...");
                        StatusText = $"Re-tentando ({deviceRetry}/{maxDeviceRetries}): {driver.DeviceName}...";
                        try
                        {
                            await CompatTask.Delay(2000, token);
                        }
                        catch (OperationCanceledException)
                        {
                            break;
                        }
                    }
                    else
                    {
                        App.Log($"[FALHA] Dispositivo '{driver.DeviceName}' esgotou todas as tentativas com erro: {driver.StatusMessage}");
                        break;
                    }
                }

                if (token.IsCancellationRequested) break;

                done++;
                itemsInCurrentBatch++;
                int pct = totalToQuery > 0 ? (done * 100) / totalToQuery : 100;

                Application.Current.Dispatcher.Invoke(() =>
                {
                    ProgressPercent = pct;
                    StatusText = $"Verificando [{done}/{totalToQuery}]: {driver.DeviceName}";
                    OnPropertyChanged(nameof(AvailableUpdatesCount));
                    OnPropertyChanged(nameof(SelectedUpdatesCount));
                    OnPropertyChanged(nameof(HasSelectedUpdates));
                });

                // Hipótese do usuário: Processar 10 itens e aguardar 20 segundos para estabilização
                if (itemsInCurrentBatch >= 10 && done < totalToQuery)
                {
                    itemsInCurrentBatch = 0;
                    App.Log($"[LOTE] Concluído lote de 10 dispositivos. Iniciando pausa preventiva de 20s para estabilização do Catálogo...");
                    for (int sec = 20; sec > 0; sec--)
                    {
                        if (token.IsCancellationRequested) break;
                        StatusText = $"Lote de 10 dispositivos concluído. Aguardando 20s para estabilização do Catálogo (restam {sec}s)...";
                        try
                        {
                            await CompatTask.Delay(1000, token);
                        }
                        catch (OperationCanceledException)
                        {
                            break;
                        }
                    }
                    if (token.IsCancellationRequested) break;
                    StatusText = $"Retomando verificação prioritária [{done}/{totalToQuery}]...";
                }
            }

            if (token.IsCancellationRequested)
            {
                StatusText = "Verificação cancelada pelo usuário.";
            }
            else
            {
                int count = AvailableUpdatesCount;
                StatusText = $"Verificação concluída. {count} atualização(ões) encontrada(s) e selecionada(s) por padrão.";
            }

            IsBusy = false;
            OnPropertyChanged(nameof(SelectedDriverDetails));
            OnPropertyChanged(nameof(AvailableUpdatesCount));
            OnPropertyChanged(nameof(SelectedUpdatesCount));
            OnPropertyChanged(nameof(HasSelectedUpdates));
        }

        public async Task CheckSingleDriverAsync(InstalledDriver driver)
        {
            if (driver == null) return;

            IsBusy = true;
            IsProgressIndeterminate = true;
            StatusText = $"Verificando catálogo para: {driver.DeviceName}...";

            try
            {
                driver.Status = DriverStatus.Checking;
                // Força re-checagem direta ao clicar no botão individual
                await CheckDriverInternalAsync(driver, forceRefresh: true);

                if (driver.Status == DriverStatus.UpdateAvailable)
                {
                    StatusText = $"Atualização encontrada: {driver.AvailableUpdate.Version} ({driver.AvailableUpdate.Date:dd/MM/yyyy})";
                }
                else if (driver.Status == DriverStatus.UpToDate)
                {
                    StatusText = "O driver atual já é a versão mais recente encontrada.";
                }
                else if (driver.Status == DriverStatus.Error)
                {
                    StatusText = $"Aviso: {driver.StatusMessage}";
                }
                else
                {
                    StatusText = "Nenhuma versão compatível localizada no Catálogo.";
                }
            }
            catch (Exception ex)
            {
                driver.Status = DriverStatus.Error;
                driver.StatusMessage = ex.Message;
                StatusText = $"Erro: {ex.Message}";
            }
            finally
            {
                IsBusy = false;
                IsProgressIndeterminate = false;
                OnPropertyChanged(nameof(SelectedDriverDetails));
                OnPropertyChanged(nameof(AvailableUpdatesCount));
                OnPropertyChanged(nameof(SelectedUpdatesCount));
                OnPropertyChanged(nameof(HasSelectedUpdates));
            }
        }

        private async Task CheckDriverInternalAsync(InstalledDriver driver, bool forceRefresh = false)
        {
            string hwid = driver.PrimaryHardwareId;
            if (CompatText.IsNullOrWhiteSpace(hwid))
            {
                driver.Status = DriverStatus.NotFound;
                return;
            }

            var queryResult = await _catalogService.SearchDriversAsync(hwid, forceRefresh);

            // Se houve falha de conexão, timeout ou sobrecarga no Catálogo após retries:
            if (!queryResult.Success)
            {
                // Se já tinha atualização válida confirmada nesta sessão, não a perde por oscilação de rede
                if (driver.AvailableUpdate != null && driver.Status == DriverStatus.UpdateAvailable)
                {
                    return;
                }

                driver.Status = DriverStatus.Error;
                driver.StatusMessage = queryResult.ErrorMessage;
                return;
            }

            var candidates = queryResult.Results;
            if (candidates == null || candidates.Count == 0)
            {
                // Se já tinha atualização confirmada, não descarta
                if (driver.AvailableUpdate != null && driver.Status == DriverStatus.UpdateAvailable)
                {
                    return;
                }

                driver.Status = DriverStatus.NotFound;
                return;
            }

            // Filtra candidatos para evitar contaminação cruzada (Anti Cross-OEM)
            var validCandidates = candidates.Where(c => IsCandidateAppropriateForDevice(driver, c)).ToList();
            if (validCandidates.Count == 0)
            {
                if (driver.AvailableUpdate != null && driver.Status == DriverStatus.UpdateAvailable)
                {
                    return;
                }

                driver.Status = DriverStatus.NotFound;
                return;
            }

            // Ordena candidatos primariamente pela DATA mais recente e secundariamente pela versão
            var comparer = new VersionComparer();
            var bestCandidate = validCandidates
                .OrderByDescending(c => c.Date ?? DateTime.MinValue)
                .ThenByDescending(c => c.Version, comparer)
                .FirstOrDefault();

            if (bestCandidate != null)
            {
                bool isNewer = VersionComparer.IsNewer(bestCandidate.Version, bestCandidate.Date,
                                                      driver.DriverVersion, driver.DriverDate,
                                                      driver.Manufacturer, bestCandidate.Company);

                if (isNewer)
                {
                    driver.AvailableUpdate = bestCandidate;
                    driver.Status = DriverStatus.UpdateAvailable;
                }
                else
                {
                    driver.AvailableUpdate = bestCandidate;
                    driver.Status = DriverStatus.UpToDate;
                }
            }
            else
            {
                driver.Status = DriverStatus.NotFound;
            }
        }

        private bool IsCandidateAppropriateForDevice(InstalledDriver driver, CatalogDriverUpdate candidate)
        {
            if (candidate == null) return false;

            string hwid = driver.PrimaryHardwareId;

            // 1. Portas seriais e barramentos de infraestrutura legada do PC (PNP0501 = Porta COM nativa da placa-mãe)
            // Esses dispositivos genéricos são mantidos nativamente pelo kernel do Windows (serial.sys).
            // Apenas drivers da própria Microsoft ou do fabricante do chipset da máquina devem atualizar a porta física COM1/COM2.
            if (hwid.IndexOf("PNP0501", StringComparison.OrdinalIgnoreCase) >= 0 ||
                (hwid.StartsWith("ACPI\\PNP", StringComparison.OrdinalIgnoreCase) && driver.DeviceClass.Equals("PORTS", StringComparison.OrdinalIgnoreCase)))
            {
                string company = candidate.Company ?? "";
                string title = candidate.Title ?? "";

                // Permite apenas se o pacote for emitido pela própria Microsoft
                bool isMicrosoft = company.IndexOf("Microsoft", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                   title.IndexOf("Microsoft", StringComparison.OrdinalIgnoreCase) >= 0;

                return isMicrosoft;
            }

            // 2. Para todos os outros dispositivos físicos reais (USB, PCI, SCSI/SATA, Monitores, Áudio, etc.):
            // Se você tiver um hardware Samsung (ex: SSD Samsung, celular USB Samsung), o Hardware ID conterá
            // o Vendor ID específico (ex: VID_04E8 ou nome Samsung) e o driver da Samsung será aceito perfeitamente!
            return true;
        }

        public async Task UpdateAllSelectedAsync()
        {
            var selectedList = Drivers.Where(d => d.IsSelected && d.Status == DriverStatus.UpdateAvailable && d.AvailableUpdate != null).ToList();
            if (selectedList.Count == 0) return;

            var confirm = MessageBox.Show(
                $"Deseja baixar e instalar as atualizações para {selectedList.Count} dispositivo(s) selecionado(s)?\n\n" +
                // ToArray(): o overload string.Join(string, IEnumerable<string>) só existe a partir do .NET 4;
                // o alvo net35 (Windows 7 RTM) usa apenas string.Join(string, string[]).
                string.Join("\n", selectedList.Select(d => $"• {d.DeviceName} -> v{d.AvailableUpdate.Version}").ToArray()) + "\n\n" +
                "Os pacotes oficiais (.cab) serão baixados e instalados automaticamente. Deseja continuar?",
                "Atualizar Drivers Selecionados",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (confirm != MessageBoxResult.Yes) return;

            IsBusy = true;
            ProgressPercent = 0;
            IsProgressIndeterminate = false;

            int successCount = 0;
            int total = selectedList.Count;
            bool anyReboot = false;

            App.Log($"--- Iniciando atualização em lote de {total} driver(s) selecionado(s) ---");

            for (int i = 0; i < total; i++)
            {
                var driver = selectedList[i];
                StatusText = $"[{i + 1}/{total}] Atualizando {driver.DeviceName}...";
                App.Log($"[{i + 1}/{total}] Preparando atualização para: {driver.DeviceName} (HWID: {driver.PrimaryHardwareId}) | Versão Atual: {driver.DriverVersion} -> Alvo: {driver.AvailableUpdate.Version}");

                try
                {
                    string downloadUrl = driver.AvailableUpdate.DownloadUrl;
                    if (string.IsNullOrEmpty(downloadUrl))
                    {
                        App.Log($"Resolvendo URL de download para UpdateId: {driver.AvailableUpdate.UpdateId}...");
                        downloadUrl = await _catalogService.ResolveDownloadUrlAsync(driver.AvailableUpdate.UpdateId);
                        driver.AvailableUpdate.DownloadUrl = downloadUrl;
                    }

                    if (string.IsNullOrEmpty(downloadUrl))
                    {
                        App.Log($"[ERRO] Não foi possível resolver a URL do .cab no Catálogo para: {driver.DeviceName} (UpdateId: {driver.AvailableUpdate.UpdateId})");
                        continue;
                    }

                    App.Log($"URL de download oficial: {downloadUrl}");
                    var progress = new Progress<int>(pct =>
                    {
                        ProgressPercent = ((i * 100) + pct) / total;
                    });

                    string cabPath = await DriverInstallerService.DownloadCabAsync(downloadUrl, progress);
                    string extractedDir = await DriverInstallerService.ExtractCabAsync(cabPath);
                    var result = await DriverInstallerService.InstallFromFolderAsync(extractedDir);

                    // Limpa temporários após a instalação
                    DriverInstallerService.CleanupTemp(cabPath, extractedDir);

                    App.Log($"Resultado da instalação para {driver.DeviceName}: Sucesso={result.Success}, Reboot={result.RebootRequired}");
                    if (result.Success)
                    {
                        successCount++;
                        if (result.RebootRequired) anyReboot = true;

                        // Atualiza as propriedades e status apenas deste dispositivo recém-atualizado!
                        await DriverEnumerator.RefreshInstalledDriverInfoAsync(driver);
                        await CheckDriverInternalAsync(driver, forceRefresh: true);

                        // Garante que o item reflita que já está atualizado
                        if (driver.AvailableUpdate != null)
                        {
                            driver.DriverVersion = driver.AvailableUpdate.Version;
                            if (driver.AvailableUpdate.Date.HasValue)
                                driver.DriverDate = driver.AvailableUpdate.Date;
                        }
                        driver.Status = DriverStatus.UpToDate;
                        driver.StatusMessage = result.RebootRequired ? "Atualizado (Requer reinicialização do PC)" : "Atualizado com sucesso";
                        driver.IsSelected = false;
                    }
                    else
                    {
                        App.Log($"[FALHA] Detalhes da recusa/erro do pnputil:\r\n{result.Message}");
                    }
                }
                catch (Exception ex)
                {
                    App.Log($"[EXCEÇÃO] Erro ao atualizar {driver.DeviceName}: {ex.Message}\r\n{ex.StackTrace}");
                }
            }

            IsBusy = false;
            ProgressPercent = 100;
            StatusText = $"Processo concluído: {successCount} de {total} drivers instalados com sucesso.";
            App.Log($"--- Atualização em lote finalizada: {successCount}/{total} com sucesso ---");

            string rebootMsg = anyReboot ? "\n\nAVISO: É necessário reiniciar o computador para concluir todas as atualizações." : "";
            MessageBox.Show($"Atualização em lote finalizada!\n\nSucesso: {successCount}/{total}{rebootMsg}", "Concluído", MessageBoxButton.OK, MessageBoxImage.Information);

            // Preserva a análise completa dos demais dispositivos, atualizando apenas os contadores e detalhes visuais
            OnPropertyChanged(nameof(SelectedDriverDetails));
            OnPropertyChanged(nameof(AvailableUpdatesCount));
            OnPropertyChanged(nameof(SelectedUpdatesCount));
            OnPropertyChanged(nameof(HasSelectedUpdates));
        }

        public async Task DownloadAndInstallSelectedAsync()
        {
            if (SelectedDriver?.AvailableUpdate == null) return;

            var update = SelectedDriver.AvailableUpdate;
            var confirm = MessageBox.Show(
                $"Deseja baixar e instalar a atualização para:\n\n" +
                $"Dispositivo: {SelectedDriver.DeviceName}\n" +
                $"Versão Atual: {SelectedDriver.DriverVersion}\n" +
                $"Nova Versão: {update.Version} ({update.Date:dd/MM/yyyy})\n\n" +
                $"Continuar?",
                "Confirmação de Atualização",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (confirm != MessageBoxResult.Yes) return;

            IsBusy = true;
            IsProgressIndeterminate = false;
            ProgressPercent = 0;
            StatusText = "Obtendo link oficial de download do Catálogo...";

            App.Log($"--- Iniciando atualização individual de driver ---");
            App.Log($"Dispositivo: {SelectedDriver.DeviceName} (HWID: {SelectedDriver.PrimaryHardwareId})");
            App.Log($"Versão Atual: {SelectedDriver.DriverVersion} ({SelectedDriver.DriverDate:dd/MM/yyyy}) -> Alvo: {update.Version} ({update.Date:dd/MM/yyyy})");

            try
            {
                string downloadUrl = update.DownloadUrl;
                if (string.IsNullOrEmpty(downloadUrl))
                {
                    App.Log($"Resolvendo URL de download para UpdateId: {update.UpdateId}...");
                    downloadUrl = await _catalogService.ResolveDownloadUrlAsync(update.UpdateId);
                    update.DownloadUrl = downloadUrl;
                }

                if (string.IsNullOrEmpty(downloadUrl))
                {
                    string msg = "Não foi possível obter o link de download (.cab) do Microsoft Update Catalog.";
                    App.Log($"[ERRO] {msg} (UpdateId: {update.UpdateId})");
                    throw new Exception(msg);
                }

                App.Log($"URL de download oficial: {downloadUrl}");
                StatusText = "Baixando arquivo .cab oficial da Microsoft...";
                var progress = new Progress<int>(pct =>
                {
                    ProgressPercent = pct;
                    StatusText = $"Baixando .cab: {pct}%";
                });

                string cabPath = await DriverInstallerService.DownloadCabAsync(downloadUrl, progress);

                StatusText = "Extraindo arquivos do driver...";
                IsProgressIndeterminate = true;
                string extractedDir = await DriverInstallerService.ExtractCabAsync(cabPath);

                StatusText = "Instalando driver via pnputil.exe...";
                var result = await DriverInstallerService.InstallFromFolderAsync(extractedDir);

                // Limpeza temporários
                DriverInstallerService.CleanupTemp(cabPath, extractedDir);

                App.Log($"Resultado da instalação: Sucesso={result.Success}, Reboot={result.RebootRequired}");
                App.Log($"Detalhes da saída do pnputil:\r\n{result.Message}");

                if (result.Success)
                {
                    StatusText = "Driver instalado com sucesso!";
                    App.Log($"Atualizando informações do dispositivo recém-instalado: {SelectedDriver.DeviceName}...");
                    await DriverEnumerator.RefreshInstalledDriverInfoAsync(SelectedDriver);
                    await CheckDriverInternalAsync(SelectedDriver, forceRefresh: true);

                    if (SelectedDriver.AvailableUpdate != null)
                    {
                        SelectedDriver.DriverVersion = SelectedDriver.AvailableUpdate.Version;
                        if (SelectedDriver.AvailableUpdate.Date.HasValue)
                            SelectedDriver.DriverDate = SelectedDriver.AvailableUpdate.Date;
                    }
                    SelectedDriver.Status = DriverStatus.UpToDate;
                    SelectedDriver.StatusMessage = result.RebootRequired ? "Atualizado (Requer reinicialização do PC)" : "Atualizado com sucesso";
                    SelectedDriver.IsSelected = false;

                    string rebootMsg = result.RebootRequired ? "\n\nAVISO: É necessário reiniciar o computador." : "";
                    MessageBox.Show($"O driver foi instalado com sucesso!{rebootMsg}", "Sucesso", MessageBoxButton.OK, MessageBoxImage.Information);

                    // Preserva a análise completa dos demais dispositivos
                    OnPropertyChanged(nameof(SelectedDriverDetails));
                    OnPropertyChanged(nameof(AvailableUpdatesCount));
                    OnPropertyChanged(nameof(SelectedUpdatesCount));
                    OnPropertyChanged(nameof(HasSelectedUpdates));
                }
                else
                {
                    StatusText = "Falha ao instalar o driver.";
                    MessageBox.Show($"A instalação falhou.\n\nDetalhes:\n{result.Message}", "Erro de Instalação", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
            catch (Exception ex)
            {
                App.Log($"[EXCEÇÃO] Erro ao instalar driver: {ex.Message}\r\n{ex.StackTrace}");
                StatusText = $"Erro: {ex.Message}";
                MessageBox.Show($"Ocorreu um erro: {ex.Message}", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                IsBusy = false;
                IsProgressIndeterminate = false;
            }
        }

        public void OpenDriverPackForSelected()
        {
            if (SelectedDriver == null || CompatText.IsNullOrWhiteSpace(SelectedDriver.PrimaryHardwareId)) return;

            try
            {
                string targetOS = OSInfoHelper.GetDriverPackOSTarget();
                string url = HardwareIdHelper.BuildDriverPackUrl(SelectedDriver.PrimaryHardwareId, targetOS);
                Process.Start(new ProcessStartInfo
                {
                    FileName = url,
                    UseShellExecute = true
                });

                StatusText = $"Página do DriverPack aberta no navegador: {SelectedDriver.DeviceName}";
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Erro ao abrir navegador: {ex.Message}", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        public async Task InstallFromFolderAsync()
        {
            using (var dialog = new System.Windows.Forms.FolderBrowserDialog())
            {
                dialog.Description = "Selecione a pasta onde os arquivos do driver (.inf) foram extraídos:";
                dialog.ShowNewFolderButton = false;

                if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                {
                    string folder = dialog.SelectedPath;

                    IsBusy = true;
                    IsProgressIndeterminate = true;
                    StatusText = $"Instalando drivers da pasta: {folder}...";

                    try
                    {
                        var result = await DriverInstallerService.InstallFromFolderAsync(folder);

                        if (result.Success)
                        {
                            StatusText = "Driver(s) instalado(s) com sucesso!";
                            string rebootMsg = result.RebootRequired ? "\n\nAVISO: É necessário reiniciar o computador." : "";
                            MessageBox.Show($"Driver(s) instalado(s) com sucesso!{rebootMsg}\n\n{result.Message}", "Sucesso", MessageBoxButton.OK, MessageBoxImage.Information);
                            await ScanDriversAsync();
                        }
                        else
                        {
                            StatusText = "Falha na instalação dos arquivos da pasta.";
                            MessageBox.Show($"Não foi possível instalar:\n\n{result.Message}", "Aviso", MessageBoxButton.OK, MessageBoxImage.Warning);
                        }
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show($"Erro: {ex.Message}", "Erro", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                    finally
                    {
                        IsBusy = false;
                        IsProgressIndeterminate = false;
                    }
                }
            }
        }

        public void CancelCurrentOperation()
        {
            _cts?.Cancel();
            StatusText = "Cancelando...";
        }

        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
