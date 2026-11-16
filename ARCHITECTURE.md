# Arquitetura e Decisões Técnicas: Driver Update Tool

Este documento contém todos os detalhes de engenharia, problemas enfrentados com a infraestrutura da Microsoft e soluções adotadas no projeto para permitir a continuidade fluida do desenvolvimento.

---

## 1. O Problema do Microsoft Update Catalog (WAF e Rate-Limiting)

O Catálogo oficial da Microsoft (`https://www.catalog.update.microsoft.com`) é protegido por um firewall de aplicação Web (Azure Front Door / Akamai WAF) com regras estritas:
1. **Comportamento sob Sobrecarga:**
   - A Microsoft **não retorna HTTP 429 nem HTTP 500**.
   - Ela retorna **HTTP 200 (OK)** com uma página incompleta de ~41 KB que não contém nem a tabela de resultados (`updateMatches`) nem a mensagem legítima de ausência (`noResultText`).
2. **Defesa Implementada em `MsCatalogService`:**
   - **Detecção de Sobrecarga:** Se a resposta não contém `updateMatches` nem `noResultText`, o sistema reconhece o *throttling* da Microsoft.
   - **Cooldown Global de 70 Segundos:** Quando detectada sobrecarga, um `SemaphoreSlim` global congela as requisições por 70 segundos. O evento `OnThrottleTick` atualiza a UI segundo a segundo para transparência.
   - **Pacing Mínimo:** 1200ms entre chamadas consecutivas.
   - **Prevenção de Sockets Zumbis:** Requisições usam `request.Headers.ConnectionClose = true`. Sem isso, o servidor da Microsoft encerrava silenciosamente o socket TCP Keep-Alive após 60s ocioso, fazendo a próxima tentativa travar em timeout de 25s.
   - **Timeout Estendido:** `HttpClient.Timeout` fixado em 45 segundos.
   - **Cache de Sessão:** `ConcurrentDictionary` com deduplicação por Hardware ID simplificado (`PCI\VEN_xxxx&DEV_yyyy`). Em PCs com 16 núcleos de CPU ou múltiplos hubs USB idênticos, apenas a 1ª consulta vai à web; as demais respondem em 0ms.
3. **Estratégia de Lotes em `MainViewModel` (Validada em Testes Reais):**
   - Os dispositivos de hardware são consultados em **lotes de 10 itens**.
   - Ao concluir 10 itens, o sistema realiza uma **pausa preventiva de 20 segundos** com contagem regressiva visual.
   - Essa pausa permite que a cota da Microsoft seja redefinida antes de atingir o bloqueio, zerando as ocorrências do cooldown de 70s.
   - **Loop de Re-tentativa Sem Pular o Item:** Se um dispositivo sofrer sobrecarga ou timeout, o sistema não avança para o próximo. Ele re-tenta o mesmo dispositivo (`maxDeviceRetries = 2`) até obter uma resposta legítima.

---

## 2. Isenção de Kernel/HAL e Ordenação Prioritária (`DevicePriorityHelper`)

Em um PC comum, existem ~100 a 120 nós reportados pelo WMI. Cerca de 70% deles são nós de infraestrutura fixa da arquitetura PC/AT mantidos pelo kernel do Windows (`ntoskrnl.exe`, `hal.dll`, `acpi.sys`):
- Processadores (`ACPI\VEN_ACPI&DEV_0007`)
- Temporizadores do sistema (8254 PIC / Timer `PNP0100`, RTC `PNP0800`, HPET `PNP0103`)
- Controladores DMA (`PNP0200`), botões ACPI, Root Hubs USB, Pontes PCI Host CPU (`DEV_1630`, `DEV_1632`, etc.).

Esses dispositivos **nunca** possuem pacotes avulsos no Catálogo. O `DevicePriorityHelper`:
1. Identifica e marca esses nós de imediato como `✔ Nativo do Sistema (Kernel)` sem realizar nenhuma requisição de rede.
2. Ordena os ~26 dispositivos de hardware reais restantes em prioridade estrita:
   - **Prioridade 1:** Placa de Vídeo (Display), Adaptadores de Rede (Net), Armazenamento (NVMe, RAID, SCSI), Som (HDAudio/Media).
   - **Prioridade 2:** Segurança (TPM, AMD PSP, Intel MEI), Chipsets OEM (SMBus, GPIO, ISA Bridge).
   - **Prioridade 3:** Portas COM e Controladoras USB xHCI.
   - **Prioridade 4:** Teclados, Mouses e dispositivos de entrada.

---

## 3. Algoritmo de Decisão de Versão (`VersionComparer`)

O Windows SetupAPI possui particularidades históricas que foram tratadas no `VersionComparer`:
1. **A Data Sintética da Microsoft (21/06/2006):**
   - Todos os drivers genéricos que vêm embutidos no Windows têm a data propositalmente congelada em 21/06/2006 (para que qualquer driver de fabricante OEM lançado depois seja instalado automaticamente).
   - Portanto, a **Data de Lançamento tem prioridade primária sobre o número de versão**.
2. **Regra Anti-Downgrade de SO (Portas COM e INF Nativos):**
   - No Windows 10/11, o driver nativo da Porta COM é `10.0.19041.1` com data de 2006. O Catálogo possui um pacote de 2018 que é do Windows 8.1 (`6.3.9600.4`).
   - O comparador verifica: se o driver instalado é do Windows 10/11 (`10.0.x`) e o candidato do Catálogo é da Microsoft com build legado (`6.x`), ele é **rejeitado**, pois o Windows PnP não permite substituir um driver 10.x por um 6.x.
3. **Filtro Anti Cross-OEM:**
   - Dispositivos de infraestrutura serial da placa-mãe (`PNP0501`) rejeitam drivers de fabricantes de celulares (Samsung, LG, Huawei) que cadastram suas interfaces USB COM com o mesmo HWID genérico.

---

## 4. Download, Instalação e Logging (`DriverInstallerService`)

1. **Subdomínio CDN do Catálogo:**
   - Os arquivos `.cab` ficam hospedados em `https://catalog.s.download.windowsupdate.com/`. A expressão regular cobre qualquer subdomínio do `windowsupdate.com`.
2. **Download e Extração:**
   - Download em streaming com reporte percentual de progresso.
   - Extração usando a ferramenta nativa `expand.exe cabPath -F:* extractDir`.
3. **Instalação via `pnputil.exe`:**
   - Windows 10 / 11: `pnputil.exe /add-driver "<inf>" /install`
   - Windows 7 / 8 / 8.1: `pnputil.exe -i -a "<inf>"`
   - Retornos `exitCode = 0` ou `3010` (sucesso com reinicialização necessária).
4. **Permissões Administrativas Obrigatórias:**
   - No `app.manifest`: `requestedExecutionLevel level="requireAdministrator"`.
   - Sem privilégios de Administrador, o `pnputil.exe` falha com "Acesso negado" (Código 5) ao gravar no `DriverStore`.
5. **Preservação de Análise:**
   - Após a instalação bem-sucedida, o sistema **NÃO chama mais `ScanDriversAsync()`**.
   - Em vez disso, chama `DriverEnumerator.RefreshInstalledDriverInfoAsync(driver)`, que lê do WMI apenas o dispositivo atualizado e o marca como `✅ Atualizado`.
   - A análise dos outros 99 dispositivos permanece 100% intacta na tela.
6. **Logging Centralizado:**
   - Todos os passos, URLs, códigos de saída e saídas do console são salvos continuamente em `app.log`.

---

## 5. Arquitetura Dual-Target (`modern` e `legacy`)

O requisito de rodar em **Windows 7 RTM** (sem SP1 e sem nenhuma atualização) é incompatível com
uma única build: o .NET Framework 4.8 exige SP1 obrigatoriamente, e sem o KB3140245 o Schannel do
SO não negocia TLS 1.2. A solução é **multi-target**, com dois artefatos que compartilham a mesma
lógica de negócio.

### 5.1. Duas edições, mesma lógica

| | `modern` | `legacy` |
|---|---|---|
| Alvo | Windows 7 SP1, 8, 8.1, 10, 11 | **Windows 7 RTM** e superiores |
| TFM | `net48` | `net35` (WPF 3.0) |
| Runtime | .NET Framework 4.8 | **CLR 2.0 — nativo do Windows 7** |
| Transporte HTTPS | `HttpClient` + Schannel do SO | `TcpClient`/`SslStream` próprio via **BouncyCastle** |
| Projeto | `DriverUpdate.App` | `DriverUpdate.App.Net35` |
| Interface | `MainWindow.xaml` | `MainWindow.Net35.xaml` (`ListView` + `GridView`) |

O `Core` é multi-target (`<TargetFrameworks>net48;net35</TargetFrameworks>`), então
comparadores, parsers e o cliente HTTP são **o mesmo código** nas duas edições. Os code-behind e a
camada MVVM também são compartilhados por *link* de arquivo — apenas o XAML muda, porque `DataGrid`
não existe no WPF 3.5.

### 5.2. Camada `Compat` e transporte HTTP abstrato

`IHttpTransport` isola o acesso à rede. No `net48` a implementação usa `HttpClient`; no `net35` usa
o transporte gerenciado com BouncyCastle. Essa é a **única** diferença de comportamento em produção,
e ela é resolvida em tempo de compilação — não há reflexão nem *branching* em runtime.

`AsyncBridge` + `TaskParallelLibrary` fornecem `TaskEx`/`Task` no `net35`, permitindo manter
`async`/`await` idêntico ao `net48`. `LangVersion=10.0` é necessário para `Dispatcher.Invoke(() => ...)`.

### 5.3. Segurança do fallback TLS

O `BouncyCastle 1.8.9` é a última versão que ainda compila para `net35`. Ele carrega três
advisories corrigidos apenas em `>= 2.3.1`:

| Advisory | Natureza | Mitigação aplicada |
|---|---|---|
| `CVE-2024-30171` | *Marvin* (Bleichenbacher em RSA) | **suítes ECDHE-only**, sem RSA key exchange |
| `CVE-2024-29857` | DoS em parsing de certificado | cadeia pequena e fixa do Catálogo |
| `CVE-2024-30172` | DoS em verificação de assinatura | servidor único e conhecido |

O fallback é usado **apenas quando o SO não negocia TLS 1.2 sozinho** e sempre contra o domínio fixo
`catalog.update.microsoft.com`, com validação de cadeia X509 explícita (inclusive hostname). Por isso
`NU1902` é suprimido no `Core`: o risco residual é aceito e documentado, não ignorado.

### 5.4. Seleção da build em tempo de execução

`Instalar-e-Executar.bat` detecta arquitetura (`PROCESSOR_ARCHITECTURE` / `PROCESSOR_ARCHITEW6432`),
build do SO (`CurrentBuildNumber`) e presença do .NET 4.8 (`Release >= 528040`) e abre a pasta
correspondente. Há planos B (troca de edição) e C (`x64` -> `x86`) automáticos.