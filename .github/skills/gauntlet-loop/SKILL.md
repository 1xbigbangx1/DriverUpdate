---
name: gauntlet-loop
description: Workflow iterativo de implementação, revisão independente e validação para projetos C#/.NET e Unity no Visual Studio 2026 com GitHub Copilot. Use quando uma tarefa complexa exigir construtor, crítico, testes e ciclos de correção.
compatibility: Visual Studio 2026 18.5+ com GitHub Copilot Agent Mode; ferramentas de subagentes variam conforme a versão.
---

# Gauntlet Loop — Visual Studio 2026

Ative este protocolo para implementação complexa, refatoração crítica, bugs difíceis e desenvolvimento Unity. Não use ciclos completos em alterações triviais.

## Contrato
1. **Baseline:** antes de editar, examine repositório, `git status`, branch, testes existentes e requisitos; não descarte mudanças preexistentes.
2. **Critérios:** escreva critérios de aceitação observáveis (funcionais, regressão, manutenção e, quando aplicável, desempenho/visual), incluindo métodos de teste e referência de comparação. Não invente referências ou resultados.
3. **Builder:** implemente a menor alteração suficiente; mantenha compatibilidade, testes e padrões existentes.
4. **Critic:** revise contra critérios e diff, preferencialmente em agente/contexto independente sem justificativas do Builder. Forneça ao crítico apenas objetivo, critérios, estado atual, diff e resultados mensuráveis. Priorize defeitos reproduzíveis e evidências; evite críticas especulativas.
5. **Loop:** o Builder corrige os problemas bloqueantes/maiores; rode novamente testes e revisão. Padrão: no máximo 3 ciclos; não continue sem progresso. Permita ampliar o limite apenas com autorização.
6. **Gate:** aprovado só quando critérios observáveis atendidos e testes relevantes executados. Se execução impossível, reporte como *não validado*, nunca como aprovado.
7. **Resultado:** relate arquivos, mudanças, comandos/testes com resultados reais, achados/correções por rodada, critérios pendentes e riscos.

## Agentes e fallback
- Use `gauntlet-orchestrator`, `gauntlet-builder` e `gauntlet-critic` em `.github/agents/` quando disponíveis.
- Delegue a subagentes SOMENTE se houver ferramenta de delegação efetivamente habilitada nesta sessão. Não alegue isolamento de contexto se o Visual Studio não o proporcionar.
- Se indisponível: execute Builder na sessão atual, produza um pacote neutro de revisão e peça revisão por `gauntlet-critic` em **nova sessão do Copilot**; retorne achados à sessão de implementação. Um autocrítico na mesma sessão é apenas verificação suplementar, não revisão independente.
- Evite que dois agentes editem os mesmos arquivos simultaneamente; use branches/worktrees separados quando realmente suportados.

## C#/.NET
- Detecte soluções e versões do SDK/TFM; não atualize dependências/frameworks sem necessidade.
- Prefira `dotnet build <solucao-ou-projeto>` e `dotnet test <solucao-ou-projeto>` quando compatíveis com o projeto e ambiente; capture erros reais.
- Para Visual Studio-specific/MSBuild, use ferramentas e workloads disponíveis; não presuma `dotnet` suficiente para .NET Framework clássico, WinForms Designer ou Unity.
- Teste bordas, concorrência, cancelamento e integridade de dados quando relevantes.

## Unity
- Antes de alterar Assets/Packages/ProjectSettings, identifique versão do Unity, fluxo de geração de scripts/assemblies e testes EditMode/PlayMode.
- Não modifique manualmente arquivos `.meta`, GUIDs, assets binários, cenas ou prefabs serializados sem ferramenta apropriada ou respaldo; preserve referências.
- Unity C# exige validação no Editor/compilador Unity; `dotnet build` isolado não equivale a compilação do projeto Unity.
- Rode EditMode/PlayMode via Unity Test Runner ou batchmode somente se Unity estiver instalado e os comandos/configurações forem conhecidos; colete logs e exit codes.
- Mudanças visuais exigem verificação da cena/UI com acesso adequado; não afirme validação visual sem observar o resultado.

## Limites de segurança
- Nunca faça `git reset --hard`, limpeza destrutiva, force push, exclusão em massa ou alterações irreversíveis sem aprovação explícita.
- Não exponha tokens/segredos em logs; não publique pacotes, builds ou releases sem autorização.
- Pare e peça orientação apenas para bloqueios que impedem decisão correta ou ações arriscadas fora do escopo autorizado.

Leia `references/review-template.md` para os formatos de revisão e relatório.
