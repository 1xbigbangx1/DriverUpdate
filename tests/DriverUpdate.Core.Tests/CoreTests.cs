using System;
using System.Reflection;
using System.Threading.Tasks;
using DriverUpdate.Core.Helpers;
using DriverUpdate.Core.Models;
using DriverUpdate.Core.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DriverUpdate.Core.Tests
{
    [TestClass]
    public class CoreTests
    {
        [TestMethod]
        public void ExtractVersionFromTitle_ShouldNotConfuseUsb3OrBluetooth5WithVersion()
        {
            // Testa via reflexão o método privado ExtractVersionFromTitle
            var method = typeof(MsCatalogService).GetMethod("ExtractVersionFromTitle", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.IsNotNull(method);

            string titleUsb = "Intel - USB - Intel(R) USB 3.0 eXtensible Host Controller - 1.0.10.255";
            string verUsb = (string)method.Invoke(null, new object[] { titleUsb });
            Assert.AreEqual("1.0.10.255", verUsb, "Não deve capturar '3.0' do USB, deve capturar a versão real '1.0.10.255'");

            string titleBt = "Realtek - Bluetooth - Realtek Bluetooth 5.1 Adapter - 1.9.1051.3000";
            string verBt = (string)method.Invoke(null, new object[] { titleBt });
            Assert.AreEqual("1.9.1051.3000", verBt, "Não deve capturar '5.1' do Bluetooth, deve capturar '1.9.1051.3000'");
        }

        [TestMethod]
        public void OSCompatibility_Windows10ShouldRejectExclusiveWindows11Drivers()
        {
            // Se o driver for apenas para Windows 11 sem menção a Windows 10
            string win11Only = "Windows 11 Client, version 24H2 and later, x64";

            // Se rodar em máquina Windows 10, deve rejeitar
            // Simulamos testando o método
            if (OSInfoHelper.GetOSFriendlyName() == "Windows 10")
            {
                bool isComp = OSInfoHelper.IsCompatibleWithCurrentOS(win11Only);
                Assert.IsFalse(isComp, "Máquina Windows 10 não pode aceitar pacote exclusivo de Windows 11");
            }
        }

        [TestMethod]
        public void VersionComparer_GenericMicrosoftDriverShouldBeUpgradedByVendorEvenIfVersionIsLower()
        {
            string currentVer = "10.0.19041.3636";
            DateTime currentDate = new DateTime(2006, 6, 21);
            string currentMfr = "(Standard system devices)";

            string candVer = "1.0.0.18";
            DateTime candDate = new DateTime(2020, 11, 2);

            bool isNewer = VersionComparer.IsNewer(candVer, candDate, currentVer, currentDate, currentMfr);

            Assert.IsTrue(isNewer, "O driver de 2020 da AMD deve prevalecer sobre o driver genérico da Microsoft de 2006, mesmo com número de versão menor");
        }

        [TestMethod]
        public void VersionComparer_DateHasPriorityOverNumericVersion()
        {
            string currentVer = "25.20.100.9000";
            DateTime currentDate = new DateTime(2021, 5, 10);

            string candVer = "2.1.0.5";
            DateTime candDate = new DateTime(2024, 8, 15);

            bool isNewer = VersionComparer.IsNewer(candVer, candDate, currentVer, currentDate);

            Assert.IsTrue(isNewer, "Driver com data de 2024 deve ser considerado mais recente que driver de 2021");
        }

        [TestMethod]
        public void VersionComparer_OlderDateMustBeRejectedEvenIfVersionIsHigher()
        {
            string currentVer = "10.0.100.1";
            DateTime currentDate = new DateTime(2023, 1, 1);

            string candVer = "99.0.0.1";
            DateTime candDate = new DateTime(2018, 5, 1);

            bool isNewer = VersionComparer.IsNewer(candVer, candDate, currentVer, currentDate);

            Assert.IsFalse(isNewer, "Driver mais antigo em data (2018) não pode sobrepor um driver mais novo instalado (2023)");
        }

        [TestMethod]
        public void VersionComparer_SameDateShouldTieBreakByVersion()
        {
            DateTime sameDate = new DateTime(2023, 6, 1);

            string currentVer = "10.50.0.1";
            string candVer = "10.50.0.5";

            bool isNewer = VersionComparer.IsNewer(candVer, sameDate, currentVer, sameDate);

            Assert.IsTrue(isNewer, "Mesma data deve desempatar pela versão numérica");
        }

        [TestMethod]
        public void InstalledDriver_StatusDisplay_ShouldShowVersionAndDate()
        {
            var driver = new InstalledDriver
            {
                DeviceName = "PCI standard ISA bridge",
                Status = DriverStatus.UpdateAvailable,
                AvailableUpdate = new CatalogDriverUpdate
                {
                    Version = "1.0.0.18",
                    Date = new DateTime(2020, 11, 2)
                }
            };

            string status = driver.StatusDisplay;

            StringAssert.Contains(status, "1.0.0.18");
            StringAssert.Contains(status, "02/11/2020");
            Assert.AreEqual("⬆️ Nova Versão: 1.0.0.18 (02/11/2020)", status);
        }

        [TestMethod]
        public void ShortenToVenDev_ShouldExtractPciVenAndDev()
        {
            string fullHwid = @"PCI\VEN_10EC&DEV_8168&SUBSYS_86771043&REV_15";
            string shortHwid = HardwareIdHelper.ShortenToVenDev(fullHwid);

            Assert.AreEqual(@"PCI\VEN_10EC&DEV_8168", shortHwid);
        }

        [TestMethod]
        public void ShortenToVenDev_ShouldExtractUsbVidAndPid()
        {
            string fullHwid = @"USB\VID_046D&PID_C08B&REV_0100";
            string shortHwid = HardwareIdHelper.ShortenToVenDev(fullHwid);

            Assert.AreEqual(@"USB\VID_046D&PID_C08B", shortHwid);
        }

        [TestMethod]
        public void BuildDriverPackUrl_ShouldCreateProperUrl()
        {
            string hwid = @"PCI\VEN_10EC&DEV_8168&SUBSYS_86771043&REV_15";
            string url = HardwareIdHelper.BuildDriverPackUrl(hwid, "windows-10-x64");

            StringAssert.StartsWith(url, "https://driverpack.io/en/hwids/");
            StringAssert.Contains(url, "windows-10-x64");
            StringAssert.Contains(url, "PCI%5CVEN_10EC");
        }

        [TestMethod]
        public async Task MsCatalogService_ShouldExtractVersionFromTitleWhenVersionIsNA()
        {
            var service = new MsCatalogService();
            string hwid = @"PCI\VEN_1022&DEV_790E";

            var queryResult = await service.SearchDriversAsync(hwid);

            Assert.IsTrue(queryResult.Success, "A consulta ao Catálogo deve ter sucesso: " + queryResult.ErrorMessage);
            Assert.IsTrue(queryResult.Results.Count > 0, "Deveria encontrar o driver AMD");
            Assert.AreNotEqual("n/a", queryResult.Results[0].Version, "A versão não deve ser 'n/a', deve ser extraída do título");
            Assert.AreEqual("1.0.0.18", queryResult.Results[0].Version);
            Assert.IsNotNull(queryResult.Results[0].Date, "A data deve ter sido parseada com sucesso");
        }

        [TestMethod]
        public void DevicePriorityHelper_ShouldIdentifyKernelHalInfrastructure()
        {
            var cpu = new InstalledDriver
            {
                DeviceName = "AMD Processor",
                DeviceClass = "Processor",
                HardwareIds = new[] { @"ACPI\VEN_ACPI&DEV_0007" },
                Manufacturer = "Advanced Micro Devices"
            };
            Assert.IsTrue(DevicePriorityHelper.IsKernelHalInfrastructure(cpu), "Processador deve ser reconhecido como Kernel/HAL");

            var timer = new InstalledDriver
            {
                DeviceName = "System timer",
                DeviceClass = "System",
                HardwareIds = new[] { @"ACPI\VEN_PNP&DEV_0100" },
                Manufacturer = "(Standard system devices)"
            };
            Assert.IsTrue(DevicePriorityHelper.IsKernelHalInfrastructure(timer), "System timer deve ser reconhecido como Kernel/HAL");

            var hostBridge = new InstalledDriver
            {
                DeviceName = "PCI standard host CPU bridge",
                DeviceClass = "System",
                HardwareIds = new[] { @"PCI\VEN_1022&DEV_1630" },
                Manufacturer = "(Dispositivos padrão do sistema)"
            };
            Assert.IsTrue(DevicePriorityHelper.IsKernelHalInfrastructure(hostBridge), "Host bridge padrão deve ser reconhecido como Kernel/HAL");

            var gpu = new InstalledDriver
            {
                DeviceName = "NVIDIA GeForce GTX 1060 3GB",
                DeviceClass = "Display",
                HardwareIds = new[] { @"PCI\VEN_10DE&DEV_1C02" },
                Manufacturer = "NVIDIA"
            };
            Assert.IsFalse(DevicePriorityHelper.IsKernelHalInfrastructure(gpu), "Placa de vídeo não pode ser considerada Kernel/HAL");
        }

        [TestMethod]
        public void DevicePriorityHelper_ShouldPrioritizeDisplayAndNetOverPeripherals()
        {
            var gpu = new InstalledDriver { DeviceClass = "Display", DeviceName = "GPU" };
            var net = new InstalledDriver { DeviceClass = "Net", DeviceName = "Rede" };
            var mouse = new InstalledDriver { DeviceClass = "Mouse", DeviceName = "Mouse" };

            var prioGpu = DevicePriorityHelper.GetScanPriority(gpu);
            var prioNet = DevicePriorityHelper.GetScanPriority(net);
            var prioMouse = DevicePriorityHelper.GetScanPriority(mouse);

            Assert.IsTrue((int)prioGpu < (int)prioMouse, "GPU deve ter prioridade maior (menor número) que Mouse");
            Assert.IsTrue((int)prioNet < (int)prioMouse, "Rede deve ter prioridade maior que Mouse");
        }

        [TestMethod]
        public void VersionComparer_ShouldRejectLegacyOsDriverOnModernWindows()
        {
            // Caso Porta COM: Windows 10 inbox (10.0.19041.1 de 2006) vs Windows 8.1 (6.3.9600.4 de 2018)
            string currVer = "10.0.19041.1";
            DateTime currDate = new DateTime(2006, 6, 21);
            string currMfr = "(Tipos de porta padrão)";

            string candVer = "6.3.9600.4";
            DateTime candDate = new DateTime(2018, 4, 26);
            string candCompany = "Microsoft";

            bool isNewer = VersionComparer.IsNewer(candVer, candDate, currVer, currDate, currMfr, candCompany);
            Assert.IsFalse(isNewer, "Driver legado 6.3 do Windows 8.1 NÃO deve ser considerado atualização para Windows 10 (10.0)");
        }

        [TestMethod]
        public void ExtractCabUrl_ShouldMatchModernCdnSubdomain()
        {
            // Trecho real do DownloadDialog.aspx do Microsoft Update Catalog.
            string html =
                "downloadInformation[0].files[0].url = " +
                "'https://catalog.s.download.windowsupdate.com/d/msdownload/update/driver/drvs/2026/01/" +
                "16270d4d-ca9d-4fb6-a0f4-e4354f3f98bb_63e362b5d90631a42779ff2986cd9e92eb2dc96f.cab';";

            string url = MsCatalogService.ExtractCabUrl(html);

            Assert.IsNotNull(url, "URL do .cab não pode ser nula");
            Assert.IsTrue(url.EndsWith(".cab", StringComparison.OrdinalIgnoreCase), "URL deve apontar para um arquivo .cab");
            Assert.IsTrue(url.IndexOf("catalog.s.download.windowsupdate.com", StringComparison.OrdinalIgnoreCase) >= 0,
                "Deve aceitar o subdomínio catalog.s.download (CDN atual da Microsoft)");
        }

        [TestMethod]
        public void ExtractCabUrl_ShouldReturnNullWhenNoCabIsPresent()
        {
            Assert.IsNull(MsCatalogService.ExtractCabUrl("<html><body>Nenhum arquivo</body></html>"));
            Assert.IsNull(MsCatalogService.ExtractCabUrl(null));
            Assert.IsNull(MsCatalogService.ExtractCabUrl(""));
        }

        [TestMethod]
        public void ExtractCabUrl_ShouldFallbackToAnyCabLink()
        {
            string html = "<a href=\"https://catalog.s.download.windowsupdate.com/x/y/arquivo.cab\">baixar</a>";
            Assert.AreEqual("https://catalog.s.download.windowsupdate.com/x/y/arquivo.cab",
                MsCatalogService.ExtractCabUrl(html));
        }

        [TestMethod]
        public void HardwareIdHelper_ShortenToSubsys_ShouldPreserveOemSubsys()
        {
            string pci = @"PCI\VEN_1002&DEV_1638&SUBSYS_88091043&REV_C8";
            Assert.AreEqual(@"PCI\VEN_1002&DEV_1638&SUBSYS_88091043", HardwareIdHelper.ShortenToSubsys(pci));

            string hdaudio = @"HDAUDIO\FUNC_01&VEN_10EC&DEV_0897&SUBSYS_104387FB&REV_1004";
            Assert.AreEqual(@"HDAUDIO\FUNC_01&VEN_10EC&DEV_0897&SUBSYS_104387FB", HardwareIdHelper.ShortenToSubsys(hdaudio));
        }
    }
}
