using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using DriverUpdate.Core.Helpers;
using DriverUpdate.Core.Compat;

namespace DriverUpdate.Core.Models
{
    public class InstalledDriver : INotifyPropertyChanged
    {
        private DriverStatus _status = DriverStatus.NotChecked;
        private CatalogDriverUpdate _availableUpdate;
        private string _statusMessage = "Não verificado";
        private bool _isSelected;
        private string _driverVersion = "";
        private DateTime? _driverDate;
        private string _manufacturer = "Desconhecido";
        private string _infName = "";
        private bool _isInstalling;
        private int _installProgress;
        private bool _isInstallIndeterminate;
        private string _installPhaseText = "";

        public bool IsInstalling
        {
            get => _isInstalling;
            set
            {
                if (_isInstalling != value)
                {
                    _isInstalling = value;
                    OnPropertyChanged();
                }
            }
        }

        public int InstallProgress
        {
            get => _installProgress;
            set
            {
                if (_installProgress != value)
                {
                    _installProgress = value;
                    OnPropertyChanged();
                }
            }
        }

        public bool IsInstallIndeterminate
        {
            get => _isInstallIndeterminate;
            set
            {
                if (_isInstallIndeterminate != value)
                {
                    _isInstallIndeterminate = value;
                    OnPropertyChanged();
                }
            }
        }

        public string InstallPhaseText
        {
            get => _installPhaseText;
            set
            {
                if (_installPhaseText != value)
                {
                    _installPhaseText = value;
                    OnPropertyChanged();
                }
            }
        }

        public string DeviceName { get; set; } = "Desconhecido";

        public string Manufacturer
        {
            get => _manufacturer;
            set
            {
                if (_manufacturer != value)
                {
                    _manufacturer = value;
                    OnPropertyChanged();
                }
            }
        }

        public string DriverVersion
        {
            get => _driverVersion;
            set
            {
                if (_driverVersion != value)
                {
                    _driverVersion = value;
                    OnPropertyChanged();
                }
            }
        }

        public DateTime? DriverDate
        {
            get => _driverDate;
            set
            {
                if (_driverDate != value)
                {
                    _driverDate = value;
                    OnPropertyChanged();
                }
            }
        }

        public string[] HardwareIds { get; set; } = new string[0];

        public string InfName
        {
            get => _infName;
            set
            {
                if (_infName != value)
                {
                    _infName = value;
                    OnPropertyChanged();
                }
            }
        }

        public string DeviceClass { get; set; } = "";
        public string DeviceId { get; set; } = "";
        public bool IsSigned { get; set; }
        public bool IsKernelHal { get; set; }

        public string PrimaryHardwareId => HardwareIds.FirstOrDefault() ?? "";
        public string ShortHardwareId => HardwareIdHelper.ShortenToVenDev(PrimaryHardwareId);

        public string CategoryName => GetFriendlyCategoryName(DeviceClass);
        public string CategoryIcon => GetCategoryIcon(DeviceClass);

        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected != value)
                {
                    _isSelected = value;
                    OnPropertyChanged();
                }
            }
        }

        public DriverStatus Status
        {
            get => _status;
            set
            {
                if (_status != value)
                {
                    _status = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(StatusDisplay));
                    OnPropertyChanged(nameof(CanSelectForUpdate));

                    // Se encontrou atualização disponível, marca automaticamente como selecionado!
                    if (_status == DriverStatus.UpdateAvailable)
                    {
                        IsSelected = true;
                    }
                    else
                    {
                        IsSelected = false;
                    }
                }
            }
        }

        public bool CanSelectForUpdate => Status == DriverStatus.UpdateAvailable;

        public string StatusMessage
        {
            get => _statusMessage;
            set
            {
                if (_statusMessage != value)
                {
                    _statusMessage = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(StatusDisplay));
                }
            }
        }

        public string StatusDisplay
        {
            get
            {
                switch (Status)
                {
                    case DriverStatus.Checking:
                        return "⏳ Verificando...";
                    case DriverStatus.UpToDate:
                        if (!string.IsNullOrEmpty(StatusMessage) && (StatusMessage.IndexOf("Kernel", StringComparison.OrdinalIgnoreCase) >= 0 || StatusMessage.IndexOf("HAL", StringComparison.OrdinalIgnoreCase) >= 0))
                        {
                            return "✔ Nativo do Sistema (Kernel)";
                        }
                        return "✅ Atualizado";
                    case DriverStatus.UpdateAvailable:
                        string ver = AvailableUpdate?.Version;
                        bool hasVer = !CompatText.IsNullOrWhiteSpace(ver) && !ver.Equals("n/a", StringComparison.OrdinalIgnoreCase);
                        string dateStr = AvailableUpdate?.Date.HasValue == true ? AvailableUpdate.Date.Value.ToString("dd/MM/yyyy") : "";

                        if (hasVer && !string.IsNullOrEmpty(dateStr))
                        {
                            return $"⬆️ Nova Versão: {ver} ({dateStr})";
                        }
                        if (hasVer)
                        {
                            return $"⬆️ Nova Versão: {ver}";
                        }
                        if (!string.IsNullOrEmpty(dateStr))
                        {
                            return $"⬆️ Nova Versão: ({dateStr})";
                        }
                        return "⬆️ Atualização Disponível";
                    case DriverStatus.NotFound:
                        return "❓ Não encontrado no Catálogo";
                    case DriverStatus.Error:
                        return $"⚠️ {StatusMessage}";
                    default:
                        return "⚪ Não verificado";
                }
            }
        }

        public CatalogDriverUpdate AvailableUpdate
        {
            get => _availableUpdate;
            set
            {
                if (_availableUpdate != value)
                {
                    _availableUpdate = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(StatusDisplay));
                    OnPropertyChanged(nameof(HasUpdateAvailable));
                }
            }
        }

        public bool HasUpdateAvailable => Status == DriverStatus.UpdateAvailable && AvailableUpdate != null;

        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        public static string GetFriendlyCategoryName(string rawClass)
        {
            if (CompatText.IsNullOrWhiteSpace(rawClass)) return "Outros dispositivos";

            switch (rawClass.ToUpperInvariant())
            {
                case "NET":
                    return "Adaptadores de rede";
                case "DISPLAY":
                    return "Adaptadores de vídeo";
                case "MEDIA":
                    return "Controladores de som, vídeo e jogos";
                case "USB":
                    return "Controladores USB (barramento serial universal)";
                case "SCSIADAPTER":
                    return "Controladores de armazenamento";
                case "DISKDRIVE":
                    return "Unidades de disco";
                case "SYSTEM":
                    return "Dispositivos de sistema";
                case "PROCESSOR":
                    return "Processadores";
                case "MONITOR":
                    return "Monitores";
                case "HIDCLASS":
                    return "Dispositivos de Interface Humana";
                case "KEYBOARD":
                    return "Teclados";
                case "MOUSE":
                    return "Mouse e outros dispositivos apontadores";
                case "PORTS":
                    return "Portas (COM e LPT)";
                case "SECURITYDEVICES":
                    return "Dispositivos de segurança";
                case "SOFTWARECOMPONENT":
                    return "Componentes de software";
                case "SOFTWAREDEVICE":
                    return "Dispositivos do software";
                case "PRINTQUEUE":
                    return "Filas de impressão";
                case "FIRMWARE":
                    return "Firmware";
                case "COMPUTER":
                    return "Computador";
                case "AUDIOENDPOINT":
                    return "Entradas e saídas de áudio";
                case "BLUETOOTH":
                    return "Bluetooth";
                case "BATTERY":
                    return "Baterias";
                case "CAMERA":
                case "IMAGE":
                    return "Câmeras";
                case "SMARTCARDREADER":
                    return "Leitores de Cartão Inteligente";
                default:
                    return $"Dispositivos ({rawClass})";
            }
        }

        public static string GetCategoryIcon(string rawClass)
        {
            if (CompatText.IsNullOrWhiteSpace(rawClass)) return "📦";

            switch (rawClass.ToUpperInvariant())
            {
                case "NET": return "🌐";
                case "DISPLAY": return "🖥️";
                case "MEDIA": return "🔊";
                case "USB": return "🔌";
                case "SCSIADAPTER":
                case "DISKDRIVE": return "💾";
                case "SYSTEM": return "⚙️";
                case "PROCESSOR": return "🔲";
                case "MONITOR": return "📺";
                case "HIDCLASS": return "🎮";
                case "KEYBOARD": return "⌨️";
                case "MOUSE": return "🖱️";
                case "PORTS": return "📠";
                case "SECURITYDEVICES": return "🔒";
                case "PRINTQUEUE": return "🖨️";
                case "FIRMWARE": return "⚡";
                case "COMPUTER": return "💻";
                case "AUDIOENDPOINT": return "🎧";
                case "BLUETOOTH": return "📶";
                case "CAMERA":
                case "IMAGE": return "📷";
                default: return "📁";
            }
        }
    }
}
