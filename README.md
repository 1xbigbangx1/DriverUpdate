# Driver Update Tool (.NET Framework 4.8 WPF)

Ferramenta nativa, leve e profissional em C# / WPF para Windows (compatível com Windows 7 SP1, 8.1, 10 e 11) para listar drivers instalados via WMI, verificar atualizações oficiais no **Microsoft Update Catalog** por Hardware ID (HWID), e baixar/instalar os pacotes oficiais `.cab` via `expand.exe` e `pnputil.exe`.

---

## 🚀 Principais Características

- **Ultra Leve e Portátil:**
  - Compilado em **.NET Framework 4.8** (`net48`), gerando um executável único de apenas **~380 KB**.
  - Não requer WebView2, Node.js ou instalação do .NET Core / .NET 6/8.
  - Compatível com máquinas antigas de bancada (Windows 7 SP1 com TLS 1.2 ativado) até o Windows 11 24H2+.
- **Detecção Inteligente de Hardware:**
  - Varredura via WMI (`Win32_PnPSignedDriver`) com deduplicação por `DeviceID` (Instance Path).
  - Reconhece dispositivos físicos reais (PCI, USB, HDAUDIO, ACPI, HID, DISPLAY, SCSI, BTH).
  - Identifica e isenta instantaneamente ~74 nós nativos de Kernel/HAL da placa-mãe (núcleos de CPU, temporizadores, controladores DMA, PIC, etc.) marcando-os como `✔ Nativo do Sistema (Kernel)`.
- **Fila Prioritária e Proteção Anti-Throttling:**
  - Varredura prioritária ordenada: **GPU -> Rede -> Armazenamento (NVMe/RAID) -> Áudio -> Segurança (TPM/PSP) -> Chipsets -> USB -> Periféricos**.
  - **Lotes de 10 Itens com Pausa de 20s:** Previne que o firewall/WAF da Microsoft ative bloqueio por taxa (*rate-limit*).
  - **Circuit Breaker de 70 Segundos:** Se o servidor da Microsoft responder com sobrecarga, o sistema congela as consultas por 70s com contagem regressiva em tempo real na tela e retoma automaticamente.
  - **Anti-Zumbi TCP:** Força `ConnectionClose = true` em cada requisição para evitar que conexões ociosas congelem e causem timeout após longas pausas.
- **Motor de Comparação Rigoroso (`VersionComparer`):**
  - Prioriza a data do driver sobre o número de versão (evitando a pegadinha da Microsoft de datar drivers genéricos em 21/06/2006).
  - **Regra Anti-Downgrade de SO:** Impede que pacotes legados de Windows 8.1/7 (`6.3.x`) sejam sugeridos para drivers nativos do Windows 10/11 (`10.0.x`), como no caso de portas seriais COM.
  - **Filtro Anti Cross-OEM:** Impede que drivers de terceiros (celulares Samsung/LG) contaminem portas seriais padrão da placa-mãe.
- **Instalação Oficial e Segura:**
  - Download em streaming direto da CDN oficial da Microsoft (`catalog.s.download.windowsupdate.com`).
  - Extração nativa via `expand.exe`.
  - Instalação oficial via `pnputil.exe` (`/add-driver ... /install` no Win 10/11 ou `-i -a` no Win 7).
  - Re-checagem seletiva apenas dos dispositivos atualizados, **preservando 100% da análise dos demais dispositivos**.
  - Requer privilégios de Administrador (`requireAdministrator` no manifesto) para gravação no Driver Store do Windows.
  - Registro minucioso de cada etapa no arquivo `app.log`.

---

## 📁 Estrutura da Solução

```text
DriverUpdate/
│
├── DriverUpdate.sln
├── README.md                          <- Este arquivo
├── ARCHITECTURE.md                    <- Documentação técnica aprofundada da arquitetura
├── .github/
│   └── copilot-instructions.md        <- Instruções de contexto para o GitHub Copilot
│
├── src/
│   ├── DriverUpdate.Core/             <- Biblioteca de lógica de negócio e serviços (.NET 4.8)
│   │   ├── Models/
│   │   │   ├── InstalledDriver.cs     <- Modelo do dispositivo (INotifyPropertyChanged)
│   │   │   └── CatalogDriverUpdate.cs <- Modelo de atualização retornado pelo catálogo
│   │   ├── Services/
│   │   │   ├── DriverEnumerator.cs    <- Listagem WMI e atualização pontual de drivers
│   │   │   ├── MsCatalogService.cs    <- Scraping, fila anti-bloqueio, cache e download de .cab
│   │   │   └── DriverInstallerService.cs <- Download, expand.exe, pnputil.exe e logging
│   │   └── Helpers/
│   │       ├── DevicePriorityHelper.cs<- Isenção de Kernel/HAL e ordenação prioritária
│   │       ├── VersionComparer.cs     <- Algoritmo de SetupAPI (Data > Versão, Anti-Downgrade)
│   │       ├── HardwareIdHelper.cs    <- Parser de HWID (VEN/DEV) e links do DriverPack
│   │       └── OSInfoHelper.cs        <- Detecção de versão e arquitetura do Windows
│   │
│   └── DriverUpdate.App/              <- Aplicação visual WPF (.NET 4.8)
│       ├── App.xaml / App.xaml.cs     <- Ponto de entrada, logging centralizado e verificação admin
│       ├── MainWindow.xaml / .cs      <- Interface estilo Gerenciador de Dispositivos
│       ├── ViewModels/
│       │   ├── MainViewModel.cs       <- Lógica de apresentação, comandos, paginação e cancelamento
│       │   └── RelayCommand.cs        <- ICommand para WPF MVVM
│       └── app.manifest               <- requestedExecutionLevel: requireAdministrator
│
└── tests/
    └── DriverUpdate.Core.Tests/       <- Testes unitários MSTest (15/15 aprovados)
        └── CoreTests.cs
```

---

## 🛠️ Como Compilar

Este projeto tem **duas edições** e **duas arquiteturas**. O app principal (`net48`) compila com `dotnet`;
a edição `legacy` (`net35` + WPF 3.0) exige o MSBuild do Visual Studio, porque o SDK não traz os
*targets* nem os *reference assemblies* do WPF 3.x.

### Testes e edição moderna (`net48`)

```powershell
# Restaura e executa os testes (gate de regressão)
dotnet restore DriverUpdate.slnf
dotnet test tests\DriverUpdate.Core.Tests\DriverUpdate.Core.Tests.csproj -c Release

# App moderno — a arquitetura vem de /p:PlatformTarget (nunca de /p:Platform)
& $msb src\DriverUpdate.App\DriverUpdate.App.csproj /restore /t:Rebuild /v:q /nologo `
    /p:Configuration=Release /p:PlatformTarget=x64 /p:OutputPath="...\out\modern\x64\"
```

### Edição legacy (`net35` + WPF 3.0)

```powershell
# 1) Core em net35 (popula o HintPath usado pelo App.Net35)
dotnet build src\DriverUpdate.Core\DriverUpdate.Core.csproj -c Release -f net35

# 2) App legacy — aqui /p:Platform é obrigatório e a saída precisa ser isolada
& $msb src\DriverUpdate.App.Net35\DriverUpdate.App.Net35.csproj /t:Rebuild /v:q /nologo `
    /p:Configuration=Release "/p:Platform=x64" /p:OutputPath="...\out\legacy\x64\"
```

> `$msb` = `C:\Program Files\Microsoft Visual Studio\2022\Community\MSBuild\Current\Bin\MSBuild.exe`

### Armadilhas conhecidas

| Sintoma | Causa | Solução |
|---|---|---|
| `NETSDK1047` | usou `/p:Platform=x86` no projeto `net48` (SDK-style) | use `/p:PlatformTarget=` |
| `MSB3644` | `dotnet build` no App `net35` | use o MSBuild do Visual Studio |
| `MC1000: ISealable` | pacote NuGet de *reference assemblies* `net35` no WPF | use os refs v3.0 do VS |
| `CS1660` | `LangVersion` < 10.0 | eleve para `10.0` no projeto `net35` |
| `CS8012` | refs v3.0 são todas `I386` | `<NoWarn>$(NoWarn);8012</NoWarn>` |

### Layout publicado

O release publica **um único** `DriverUpdate.zip` com:

```
DriverUpdate\
  Instalar-e-Executar.bat   <- detecta o SO e abre a build certa
  LEIA-ME.txt
  legacy\x86\   legacy\x64\   -> Windows 7 RTM+ / 8 (CLR 2.0 + TLS via BouncyCastle)
  modern\x86\   modern\x64\   -> .NET 4.8 presente (HttpClient + Schannel)
```

Os binários também ficam em `src\DriverUpdate.App\bin\Release\net48\` (moderno) e
em `src\DriverUpdate.App.Net35\bin\Release\<Platform>\` (legacy).
