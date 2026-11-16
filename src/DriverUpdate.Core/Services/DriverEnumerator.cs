using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Management;
using System.Threading.Tasks;
using DriverUpdate.Core.Models;
using DriverUpdate.Core.Compat;

namespace DriverUpdate.Core.Services
{
    public static class DriverEnumerator
    {
        public static async Task<List<InstalledDriver>> GetInstalledDriversAsync()
        {
            return await CompatTask.Run(() =>
            {
                var list = new List<InstalledDriver>();

                string query = "SELECT DeviceName, Manufacturer, DriverVersion, DriverDate, HardWareID, InfName, DeviceClass, DeviceID, IsSigned " +
                               "FROM Win32_PnPSignedDriver WHERE DeviceName IS NOT NULL";

                try
                {
                    using (var searcher = new ManagementObjectSearcher("root\\CIMV2", query))
                    using (var collection = searcher.Get())
                    {
                        foreach (ManagementObject obj in collection)
                        {
                            using (obj)
                            {
                                var rawHwid = obj["HardWareID"];
                                if (rawHwid == null) continue;

                                string[] hwids;
                                if (rawHwid is string[] arr)
                                {
                                    hwids = arr;
                                }
                                else if (rawHwid is string str)
                                {
                                    if (CompatText.IsNullOrWhiteSpace(str)) continue;
                                    hwids = new[] { str.Trim() };
                                }
                                else
                                {
                                    string strVal = rawHwid.ToString();
                                    if (CompatText.IsNullOrWhiteSpace(strVal)) continue;
                                    hwids = new[] { strVal.Trim() };
                                }

                                if (hwids.Length == 0 || CompatText.IsNullOrWhiteSpace(hwids[0])) continue;

                                string firstHwid = hwids[0];

                                // Filtra dispositivos físicos conhecidos (PCI, USB, HDAUDIO, ACPI, HID, DISPLAY, SCSI, BTH)
                                bool isPhysical = firstHwid.StartsWith("PCI\\", StringComparison.OrdinalIgnoreCase) ||
                                                  firstHwid.StartsWith("USB\\", StringComparison.OrdinalIgnoreCase) ||
                                                  firstHwid.StartsWith("HDAUDIO\\", StringComparison.OrdinalIgnoreCase) ||
                                                  firstHwid.StartsWith("ACPI\\", StringComparison.OrdinalIgnoreCase) ||
                                                  firstHwid.StartsWith("HID\\", StringComparison.OrdinalIgnoreCase) ||
                                                  firstHwid.StartsWith("DISPLAY\\", StringComparison.OrdinalIgnoreCase) ||
                                                  firstHwid.StartsWith("SCSI\\", StringComparison.OrdinalIgnoreCase) ||
                                                  firstHwid.StartsWith("BTH\\", StringComparison.OrdinalIgnoreCase);

                                if (!isPhysical) continue;

                                // Ignora volumes lógicos e cópias de sombra de snapshot (STORAGE\Volume*)
                                if (firstHwid.StartsWith("STORAGE\\Volume", StringComparison.OrdinalIgnoreCase))
                                    continue;

                                string devName = obj["DeviceName"]?.ToString() ?? "Dispositivo Desconhecido";
                                string manufacturer = obj["Manufacturer"]?.ToString() ?? "Desconhecido";
                                string driverVersion = obj["DriverVersion"]?.ToString() ?? "";
                                string infName = obj["InfName"]?.ToString() ?? "";
                                string deviceClass = obj["DeviceClass"]?.ToString() ?? "";
                                string deviceId = obj["DeviceID"]?.ToString() ?? "";
                                bool isSigned = obj["IsSigned"] as bool? ?? false;
                                DateTime? driverDate = ParseWmiDate(obj["DriverDate"]?.ToString());

                                list.Add(new InstalledDriver
                                {
                                    DeviceName = devName,
                                    Manufacturer = manufacturer,
                                    DriverVersion = driverVersion,
                                    DriverDate = driverDate,
                                    HardwareIds = hwids,
                                    InfName = infName,
                                    DeviceClass = deviceClass,
                                    DeviceId = deviceId,
                                    IsSigned = isSigned
                                });
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Erro ao listar drivers via WMI: {ex.Message}");
                }

                // Chave de unicidade no Windows PnP deve ser o DeviceId (Instance Path) para não descartar placas de rede duplas
                return list
                    .GroupBy(d => string.IsNullOrEmpty(d.DeviceId) ? d.PrimaryHardwareId : d.DeviceId)
                    .Select(g => g.First())
                    .OrderBy(d => d.DeviceClass)
                    .ThenBy(d => d.DeviceName)
                    .ToList();
            });
        }

        /// <summary>
        /// Atualiza as informações de versão, data e fabricante do driver instalado para um dispositivo específico
        /// consultando diretamente o Win32_PnPSignedDriver no WMI, sem precisar re-escanear todo o computador.
        /// </summary>
        public static async Task RefreshInstalledDriverInfoAsync(InstalledDriver driver)
        {
            if (driver == null || CompatText.IsNullOrWhiteSpace(driver.DeviceId)) return;

            await CompatTask.Run(() =>
            {
                try
                {
                    string escapedDeviceId = driver.DeviceId.Replace("\\", "\\\\").Replace("'", "\\'");
                    string query = $"SELECT DriverVersion, DriverDate, Manufacturer, InfName, IsSigned " +
                                   $"FROM Win32_PnPSignedDriver WHERE DeviceID = '{escapedDeviceId}'";

                    using (var searcher = new ManagementObjectSearcher("root\\CIMV2", query))
                    using (var collection = searcher.Get())
                    {
                        foreach (ManagementObject obj in collection)
                        {
                            using (obj)
                            {
                                string ver = obj["DriverVersion"]?.ToString();
                                if (!string.IsNullOrEmpty(ver)) driver.DriverVersion = ver;

                                string mfr = obj["Manufacturer"]?.ToString();
                                if (!string.IsNullOrEmpty(mfr)) driver.Manufacturer = mfr;

                                string inf = obj["InfName"]?.ToString();
                                if (!string.IsNullOrEmpty(inf)) driver.InfName = inf;

                                var signed = obj["IsSigned"] as bool?;
                                if (signed.HasValue) driver.IsSigned = signed.Value;

                                var date = ParseWmiDate(obj["DriverDate"]?.ToString());
                                if (date.HasValue) driver.DriverDate = date;

                                break;
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Erro ao atualizar info do driver via WMI: {ex.Message}");
                }
            });
        }

        private static DateTime? ParseWmiDate(string wmiDate)
        {
            if (CompatText.IsNullOrWhiteSpace(wmiDate) || wmiDate.Length < 8) return null;

            try
            {
                if (DateTime.TryParseExact(wmiDate.Substring(0, 8), "yyyyMMdd",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
                {
                    return dt;
                }
            }
            catch { }

            return null;
        }
    }
}
