using System;
using DriverUpdate.Core.Models;

namespace DriverUpdate.Core.Helpers
{
    public enum DeviceScanPriority
    {
        CriticalHardware = 1,     // Placas de Vídeo, Rede, Áudio, Controladoras de Armazenamento
        ChipsetAndSecurity = 2,   // Segurança (PSP, TPM), Chipsets da placa-mãe (SMBus, GPIO)
        PortsAndControllers = 3,  // Portas COM, Host Controllers USB
        Peripherals = 4,          // Teclados, Mouses, Dispositivos HID
        Other = 5,                // Demais dispositivos físicos
        KernelHalExcluded = 99    // Dispositivos nativos do Kernel/HAL (isentos de consulta online)
    }

    public static class DevicePriorityHelper
    {
        /// <summary>
        /// Determina se o dispositivo é um recurso estático integrado ao Kernel/HAL do Windows
        /// (como núcleos de CPU, temporizadores 8254, controladores DMA/PIC, botões ACPI, volumes VSS).
        /// Esses nós nunca possuem drivers avulsos no Catálogo da Microsoft e não devem gerar tráfego de rede.
        /// </summary>
        public static bool IsKernelHalInfrastructure(InstalledDriver driver)
        {
            if (driver == null) return false;

            string hwid = (driver.PrimaryHardwareId ?? "").ToUpperInvariant();
            string name = (driver.DeviceName ?? "").ToUpperInvariant();
            string mfr = (driver.Manufacturer ?? "").ToUpperInvariant();
            string cls = (driver.DeviceClass ?? "").ToUpperInvariant();

            // 1. Processadores (núcleos lógicos de CPU gerenciados por amdppm.sys / intelppm.sys nativos do Windows)
            if (cls == "PROCESSOR" || hwid.Contains("ACPI0007") || hwid.Contains("DEV_0007"))
                return true;

            // 2. Volumes e Snapshots de disco VSS
            if (cls.Contains("VOLUME") || hwid.StartsWith(@"STORAGE\VOLUME"))
                return true;

            // 3. Nós de infraestrutura ACPI / HAL padrão da arquitetura PC / AT
            if (hwid.Contains("FIXEDBUTTON") || hwid.Contains("DEV_0C0C") || hwid.Contains("DEV_0C0E") || hwid.Contains("DEV_0010"))
                return true;
            if (hwid.Contains("DEV_0000") || hwid.Contains("DEV_0100") || hwid.Contains("DEV_0103") || hwid.Contains("DEV_0200"))
                return true;
            if (hwid.Contains("DEV_0800") || hwid.Contains("DEV_0B00") || hwid.Contains("DEV_0C01") || hwid.Contains("DEV_0C02") || hwid.Contains("DEV_0C04") || hwid.Contains("DEV_0C14"))
                return true;
            if (hwid.Contains("DEV_0A08") || hwid.Contains("DEV_0A03")) // PCI Express Root Complex
                return true;

            // 4. Pontes Host CPU e PCI-to-PCI padrão do kernel Windows (pci.sys)
            if (name.Contains("HOST CPU BRIDGE") || name.Contains("PCI-TO-PCI BRIDGE"))
            {
                if (mfr.Contains("MICROSOFT") || mfr.Contains("STANDARD") || mfr.Contains("PADRÃO") || mfr.Contains("PADRAO"))
                    return true;
            }

            // 5. Generic disk drives usando disk.sys universal
            if (cls == "DISKDRIVE" && (mfr.Contains("STANDARD") || mfr.Contains("PADRÃO") || mfr.Contains("PADRAO")))
                return true;

            // 6. Nós de barramento USB interno (Root Hubs e Dispositivos Compostos genéricos do Windows usbccgp / usbhub3)
            if (hwid.Contains("ROOT_HUB") || name.Contains("ROOT HUB") || name.Contains("COMPOSITE DEVICE"))
            {
                if (mfr.Contains("STANDARD") || mfr.Contains("MICROSOFT") || mfr.Contains("PADRÃO") || mfr.Contains("PADRAO"))
                    return true;
            }

            // 7. Dispositivos genéricos de entrada USB Input Device / HID Consumers padrão do Windows
            if (name == "USB INPUT DEVICE" || name.StartsWith("HID-COMPLIANT"))
            {
                if (mfr.Contains("MICROSOFT") || mfr.Contains("STANDARD") || mfr.Contains("PADRÃO") || mfr.Contains("PADRAO"))
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Define a ordem prioritária de consulta dos dispositivos reais.
        /// Dispositivos mais propensos a receber drivers frequentes (GPU, Rede, Som, Armazenamento)
        /// são consultados primeiro.
        /// </summary>
        public static DeviceScanPriority GetScanPriority(InstalledDriver driver)
        {
            if (IsKernelHalInfrastructure(driver))
                return DeviceScanPriority.KernelHalExcluded;

            string cls = (driver.DeviceClass ?? "").ToUpperInvariant();
            string name = (driver.DeviceName ?? "").ToUpperInvariant();

            // Prioridade 1: Vídeo, Rede, Áudio, Armazenamento
            if (cls == "DISPLAY") return DeviceScanPriority.CriticalHardware;
            if (cls == "NET") return DeviceScanPriority.CriticalHardware;
            if (cls == "MEDIA") return DeviceScanPriority.CriticalHardware;
            if (cls == "SCSIADAPTER" || cls == "HDC") return DeviceScanPriority.CriticalHardware;
            if (cls == "BLUETOOTH") return DeviceScanPriority.CriticalHardware;

            // Prioridade 2: Segurança e Chipsets Reais (AMD/Intel)
            if (cls == "SECURITYDEVICES") return DeviceScanPriority.ChipsetAndSecurity;
            if (name.Contains("AMD") || name.Contains("INTEL") || name.Contains("REALTEK") || name.Contains("CHIPSET") || name.Contains("SMBUS") || name.Contains("GPIO"))
                return DeviceScanPriority.ChipsetAndSecurity;

            // Prioridade 3: Portas e Controladoras USB
            if (cls == "PORTS") return DeviceScanPriority.PortsAndControllers;
            if (cls == "USB") return DeviceScanPriority.PortsAndControllers;

            // Prioridade 4: Periféricos de entrada
            if (cls == "HIDCLASS" || cls == "MOUSE" || cls == "KEYBOARD")
                return DeviceScanPriority.Peripherals;

            return DeviceScanPriority.Other;
        }
    }
}
