# Instruções de Contexto para GitHub Copilot (Visual Studio)

Este repositório contém a **Driver Update Tool**, uma ferramenta nativa, leve e profissional em C# / WPF para Windows (compatível de Windows 7 SP1 até Windows 11).

---

## 🎯 Princípios Fundamentais do Projeto

1. **Plataforma e Framework (.NET Framework 4.8):**
   - O projeto está configurado intencionalmente em **.NET Framework 4.8** (`net48`).
   - **NÃO migre** para .NET 6, .NET 8 ou .NET Core. O .NET 4.8 foi escolhido para manter o `.exe` em ~380 KB e rodar nativamente em qualquer máquina de bancada sem exigir pacotes extras de runtime.
   - **NÃO introduza** dependências pesadas, como WebView2, CefSharp ou navegadores embutidos. O Catálogo é consultado puramente via HTTP com `HtmlAgilityPack` e `HttpClient`.

2. **Gerenciamento de Taxa no Microsoft Update Catalog (Anti-Throttling):**
   - O Catálogo da Microsoft aplica *rate-limiting* silencioso (retorna HTTP 200 com HTML de ~41KB sem `updateMatches` e sem `noResultText`).
   - O sistema opera em **lotes de 10 dispositivos**, seguido de uma **pausa preventiva de 20 segundos** (`await Task.Delay(20000, token)`).
   - O intervalo mínimo entre chamadas individuais é de **1200ms** (`MinimumPacingInterval`).
   - Se ocorrer sobrecarga, o `Circuit Breaker` de **70 segundos** (`_globalThrottleCooldownUntil`) congela novas requisições.
   - Todas as requisições HTTP usam `request.Headers.ConnectionClose = true` para evitar sockets zumbis após longos períodos ociosos.
   - O `HttpClient.Timeout` deve permanecer em pelo menos **45 segundos**.
   - Em caso de falha/timeout em um dispositivo, o loop de verificação **NUNCA pula** o dispositivo; ele deve re-tentar o mesmo item antes de avançar.

3. **Filtragem de Hardware e Isenção de Kernel/HAL:**
   - Cerca de 70 dispositivos (processadores, temporizadores `PNP0100`, DMA `PNP0200`, PIC `PNP0000`, botões ACPI, root hubs) são mantidos nativamente pelo kernel do Windows e nunca possuem drivers avulsos no Catálogo.
   - `DevicePriorityHelper.IsKernelHalInfrastructure(d)` detecta esses nós e os marca como `✔ Nativo do Sistema (Kernel)` com 0 requisições de rede.
   - Os dispositivos reais restantes são ordenados por prioridade estrita: GPU -> Rede -> Armazenamento -> Áudio -> Segurança -> Chipsets -> USB -> Periféricos.

4. **Comparação de Versões (`VersionComparer`):**
   - **A data do driver tem prioridade primária sobre a versão** (para tratar a data sintética de 21/06/2006 dos drivers genéricos do Windows).
   - **Regra Anti-Downgrade:** Drivers nativos do Windows 10/11 (`10.0.x`) nunca devem aceitar pacotes legados da Microsoft de Windows 8.1/7 (`6.3.x` ou inferiores), como ocorre na Porta COM (`PNP0501`).
   - **Filtro Anti Cross-OEM:** Portas seriais genéricas da placa-mãe rejeitam drivers de fabricantes de celulares (Samsung, LG, Huawei).

5. **Download e Instalação (`DriverInstallerService`):**
   - O download do `.cab` vem de `https://catalog.s.download.windowsupdate.com/` (a regex de URL deve aceitar subdomínios).
   - Extração usando `expand.exe cabPath -F:* extractDir`.
   - Instalação via `pnputil.exe` (`/add-driver <inf> /install` no Win 10/11 ou `-i -a` no Win 7/8).
   - Requer privilégios de Administrador (`requestedExecutionLevel level="requireAdministrator"` no `app.manifest`).
   - **IMPORTANTE:** Após instalar um driver, **NUNCA chame `ScanDriversAsync()`**, pois isso apaga a lista e destrói toda a análise dos outros 99 dispositivos. Chame apenas `DriverEnumerator.RefreshInstalledDriverInfoAsync(driver)` para atualizar pontualmente o dispositivo que acabou de ser instalado.

6. **Testes Unitários:**
   - O projeto de testes `DriverUpdate.Core.Tests` contém testes para os comparadores, resolução de URLs, extração e prioridades.
   - Execute sempre: `dotnet test tests/DriverUpdate.Core.Tests/DriverUpdate.Core.Tests.csproj`.
