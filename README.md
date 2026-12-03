# Driver Update Tool (.NET Framework WPF)

Ferramenta nativa, leve e profissional em C# / WPF para Windows para listar drivers instalados via WMI, verificar atualizações oficiais no **Microsoft Update Catalog** por Hardware ID (HWID) e baixar/instalar os pacotes oficiais `.cab` via `expand.exe` e `pnputil.exe`.

Duas edições, uma base de código:

| Edição | Alvo | Requisitos no PC | Transporte HTTP |
|---|---|---|---|
| **modern** | .NET Framework 4.8 (`net48`) | Windows 7 SP1+ com .NET 4.8 | `HttpClient` + Schannel |
| **legacy** | .NET Framework 3.5 (`net35`) + WPF 3.0 | Windows 7 RTM+ (CLR 2.0 inbox) | BouncyCastle (TLS 1.2 sem depender do Schannel) |

- Sem WebView2, sem Node.js, sem .NET Core/.NET 6/8.
- Executável moderno com poucos KB + dependências (`HtmlAgilityPack`, `BouncyCastle`).

---

## 🚀 Principais Características

### Detecção Inteligente de Hardware
- Varredura via WMI (`Win32_PnPSignedDriver`) com deduplicação por `DeviceID` (Instance Path).
- Reconhece dispositivos físicos reais (PCI, USB, HDAUDIO, ACPI, HID, DISPLAY, SCSI, BTH).
- Identifica e isenta instantaneamente ~74 nós nativos de Kernel/HAL da placa-mãe (núcleos de CPU, temporizadores, DMA, PIC, RTC, root hubs, bridges) marcando-os como `✔ Nativo do Sistema (Kernel)` — **zero requisições de rede**.
- **Re-escaneamento pontual:** cada dispositivo pode ser re-lido do WMI individualmente sem apagar a análise dos demais.

### Fila Prioritária e Proteção Anti-Throttling
- Ordem de varredura: **GPU → Rede → Armazenamento (NVMe/RAID) → Áudio → Segurança (TPM/PSP) → Chipsets → USB → Periféricos**.
- **Lotes de 10 itens com pausa de 20s:** mantém a taxa abaixo do limite do WAF da Microsoft.
- **Circuit Breaker de 70s:** quando o Catálogo responde com sobrecarga (HTTP 200 + HTML sem `updateMatches`/`noResultText`), o tráfego é congelado por 70s com contagem regressiva na UI.
- **Anti-Zumbi TCP:** `Connection: close` em cada requisição, evitando sockets congelados após pausas longas.
- **Re-tentativa estrita:** um dispositivo que falhou é re-tentado (até 2x) — nunca é pulado.
- **Cache de sessão por HWID:** dispositivos com HWID idêntico (16 núcleos de CPU, hubs repetidos) consultam a web uma única vez.

### Busca no Catálogo com Precisão de OEM
- Consulta primeiro pelo HWID **com `SUBSYS`** (ex.: `PCI\VEN_1002&DEV_1638&SUBSYS_88091043`), evitando baixar pacotes de outro fabricante (ex.: pacote HP em placa ASUS).
- Fallback para `VEN&DEV` apenas quando não há resultado específico — e **desativado** para dispositivos padrão de `System` com `SUBSYS` próprio (evita falsos positivos como `PCI standard ISA bridge`).

### Motor de Comparação Rigoroso (`VersionComparer`)
- **Data tem prioridade sobre versão** (trata a data sintética de 21/06/2006 dos drivers inbox).
- **Anti-downgrade de SO:** pacotes legados `6.x` (Win 7/8.1) nunca substituem drivers nativos `10.0.x` do Windows 10/11.
- **Anti cross-OEM:** portas seriais genéricas da placa-mãe rejeitam drivers de celulares (Samsung/LG/Huawei).

### Instalação Oficial com Validação Honesta
- Download em streaming da CDN oficial (`catalog.s.download.windowsupdate.com`), extração via `expand.exe` e instalação via `pnputil.exe` (`/add-driver ... /install` no Win 10/11, `-i -a` no Win 7).
- **Sem falsos positivos:** `pnputil` retorna `0` mesmo quando apenas copia o `.inf` para o Driver Store. O app re-lê a versão/data **real** do WMI e só marca `✅ Atualizado` se o dispositivo realmente mudou (ou se há reboot pendente `3010`). Caso contrário, reporta: *"Pacote adicionado ao repositório, mas o Windows não aplicou ao dispositivo"*.
- **Preservação de análise:** após instalar, apenas o item afetado é atualizado — os demais mantêm seus status.
- Requer Administrador (`requireAdministrator` no manifesto) para gravar no Driver Store.
- Log detalhado de cada etapa em `app.log` (URL, bytes, INFs, linha de comando, exit code e saída completa).

### Interface (UI/UX)
- Lista agrupada por categoria no estilo Gerenciador de Dispositivos, com `Expander` por grupo.
- **Filtro por status:** `Todos`, `Com Atualização`, `Atualizados`, `Não Encontrados`, `Com Erro / Aviso`, `Não Verificados`.
- **Ocultar Nativos (Kernel)** — ativo por padrão, esconde os ~74 nós de infraestrutura.
- **Recolher Todas / Expandir Todas** e **recolhimento automático em tempo real**: ao terminar a checagem, categorias sem nenhuma atualização se fecham sozinhas (só quando todos os seus itens já foram verificados).
- **Barra de progresso inline na linha do driver** (`Baixando 45%`, `Extraindo...`, `Instalando...`, `Validando...`), tanto no lote quanto na instalação individual.
- **Menu de contexto (botão direito):** Instalar Esta Atualização *(só quando há atualização)*, Checar no Catálogo, Re-escanear Driver no Windows (WMI), Copiar Hardware ID e Abrir no DriverPack.
- Busca textual por nome, fabricante, categoria ou Hardware ID.

---

## 📁 Estrutura da Solução

```text
DriverUpdate/
│
├── DriverUpdate.sln
├── DriverUpdate.slnf                  <- filtro de solução para build/testes via dotnet
├── README.md                          <- Este arquivo
├── ARCHITECTURE.md                    <- Documentação técnica aprofundada
├── .github/
│   └── copilot-instructions.md        <- Contexto para o GitHub Copilot
│
├── src/
│   ├── DriverUpdate.Core/             <- Lógica de negócio (multi-target net48 + net35)
│   │   ├── Models/                    <- InstalledDriver, CatalogDriverUpdate, DriverStatus
│   │   ├── Services/
│   │   │   ├── DriverEnumerator.cs    <- Listagem WMI e refresh pontual por DeviceID
│   │   │   ├── MsCatalogService.cs    <- Scraping, fila anti-bloqueio, cache e resolução de .cab
│   │   │   └── DriverInstallerService.cs <- Download, expand.exe, pnputil.exe e logging
│   │   ├── Services/Http/             <- Camada de transporte (HttpClient / HttpWebRequest / BouncyCastle)
│   │   ├── Compat/                    <- Shims para CLR 2.0 (Task, Text, Progress, Stream)
│   │   └── Helpers/
│   │       ├── DevicePriorityHelper.cs<- Isenção de Kernel/HAL e ordenação prioritária
│   │       ├── VersionComparer.cs     <- Data > Versão, anti-downgrade de SO
│   │       ├── HardwareIdHelper.cs    <- Parser de HWID (VEN/DEV e SUBSYS) e DriverPack
│   │       └── OSInfoHelper.cs        <- Detecção de versão e arquitetura do Windows
│   │
│   ├── DriverUpdate.App/              <- App moderno (WPF, net48)
│   │   ├── App.xaml(.cs)              <- Entrada, logging centralizado, verificação de admin
│   │   ├── Views/MainWindow.xaml(.cs) <- Grade agrupada, filtros, expanders e menu de contexto
│   │   ├── ViewModels/                <- MainViewModel (comandos, lotes, instalação) e RelayCommand
│   │   ├── Converters/                <- StatusColorConverter, BooleanToVisibilityConverter
│   │   └── app.manifest               <- requireAdministrator
│   │
│   └── DriverUpdate.App.Net35/        <- App legacy (WPF 3.0, net35)
│
└── tests/
    └── DriverUpdate.Core.Tests/       <- MSTest (16/16 aprovados)
        └── CoreTests.cs
```

---

## 🛠️ Como Compilar

O app principal (`net48`) compila com `dotnet`; a edição `legacy` (`net35` + WPF 3.0) exige o MSBuild do Visual Studio, porque o SDK não traz os *targets* nem os *reference assemblies* do WPF 3.x.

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
| `MSB3027` / `MSB3021` | `DriverUpdate.exe` aberto durante o build | feche o app antes de compilar |

### Layout publicado

O release publica **um único** `DriverUpdate.zip` com:

```
DriverUpdate\
  Instalar-e-Executar.bat   <- detecta o SO e abre a build certa
  LEIA-ME.txt
  legacy\x86\   legacy\x64\   -> Windows 7 RTM+ / 8 (CLR 2.0 + TLS via BouncyCastle)
  modern\x86\   modern\x64\   -> .NET 4.8 presente (HttpClient + Schannel)
```

Binários de desenvolvimento também ficam em `src\DriverUpdate.App\bin\Release\net48\` (moderno) e em `src\DriverUpdate.App.Net35\bin\Release\<Platform>\` (legacy).

---

## 🔎 Observações de uso

- Execute **como Administrador** (o manifesto já solicita elevação) — sem isso o `pnputil.exe` falha com *Acesso negado*.
- A checagem em lote é deliberadamente lenta (10 itens + 20s de pausa) para não ser bloqueada pelo WAF da Microsoft.
- Drivers marcados como `✔ Nativo do Sistema (Kernel)` não possuem pacotes avulsos no Catálogo; use o filtro **Ocultar Nativos** para limpar a visão.
- Um pacote pode ser adicionado ao Driver Store sem ser aplicado ao dispositivo (SUBSYS incompatível); nesse caso o app mantém a versão real e informa o motivo.
