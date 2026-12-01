# Matport VI / BRA VIce: resumo do projeto para a próxima sessão

Atualizado em 30/11/2026, de manhã. Adendo de 01/12/2026 logo abaixo.

## Adendo 01/12/2026 (pasta D:\Downloads\BR_Matport-VI_Nvidia_AMD-3.3.1 (2)): nada disto foi testado em jogo

| Mudança | Arquivos | Como desligar / voltar |
|---|---|---|
| **Crash 0x80070057 ("a host command list did not close")**: a camada de depuração (build diag, `VICTORY_D3D12_DEBUG=1`) mostrou `CopyTextureRegion` com "Subresource is too large" e "destination region extends past" de R32G32B32A32 para BC5/BC7. As cópias do jogo (bake de decorações) iam com o índice de nível da textura inteira para uma cópia do host feita com menos níveis (pequena por falta de VRAM ou só dos níveis vistos). Agora o índice é convertido; se a cópia não tem aquele nível, a cópia do jogo fica de fora e a textura cresce na hora; texturas que a placa escreve não são mais feitas pequenas; `CopyResource` entre formas diferentes fica de fora | `victory-gpu/src/resource.rs` (`host_subresource`, `same_shape`, `grow_now`, `make_small`), `list.rs` (`copy_resource`, `copy_texture_region`, `read_back`), teste em `a_placed_texture_is_kept_from_the_level_viewed` | No log: "a title copy named a level its host copy made of fewer levels lacks" |
| Memo das checagens de cópias por faixa: antes um contador global, mexido por qualquer escrita, fazia o memo responder 0 de 5.000–10.000 checagens por frame. Agora só mudanças nas páginas da própria faixa (journal, bits PUBLISHED/BESIDE) ou na lista `ahead` (quando a resposta dependeu dela) derrubam a resposta lembrada | `victory-gpu/src/watch.rs` (`PAGE_GEN`, `unchanged_since`, `nothing_new_how`), `shadow.rs` (`Shadow::nothing_new`), teste `a_remembered_answer_stands_when_memory_elsewhere_is_written` em `host.rs` | `VICTORY_LOOK_MEMO=0`. Sem backup exato do `watch.rs`/`shadow.rs` de antes |
| Pool de texturas: encaixe mais justo (best-fit) e pedaços "descansando" não contam como espaço livre (foxhound 47bd47b, parte de GPU) | `victory-gpu/src/pool.rs` | Backup em `backups/antes-patches-foxhound-2026-12-01/src` |
| `join_ranges` no lugar (foxhound c4a74c1) | `victory-gpu/src/host.rs` | Mesmo backup |
| BRA VIce: padrões de FPS aplicados uma vez (`FpsDefaults` no library.json), sem mexer no que o usuário escolheu; "original" corrigido (lodScale 0,75, objetos pequenos 1,5, grama 0,5, sombras de partículas desligadas: o settings.xml do jogo); texturas Média em placas < 10 GB; textos com números dos logs | `launcher/MainForm.cs`, `launcher/GameEntry.cs` | `backups/antes-padroes-fps-2026-12-01` |

Conferir no próximo log: a linha `copies' looks for nothing new per frame` deve mostrar milhares "answered by the copy's memo" (era 0); `texture blocks` / `texture queue's room`; e se o `0x80070057` some com texturas Média. Foxhound 84ec8c4e (texturas nos buracos dos blocos) não se aplica: aqui não há pool na RAM do PC, e o espaço livre nos blocos já entra na conta da fila.

## Onde está cada coisa

| O quê | Onde |
|---|---|
| **Repositório no GitHub** | `github.com/0moonknight/BR_Matport-VI_Nvidia_AMD`. A `main` é a dos jogadores. A branch **`teste`** tem tudo desta sessão |
| **Clone local do repositório** | `D:\Hack\repo_BR_Matport-VI_Nvidia_AMD` (branch `teste`). Identidade do git configurada só nesta pasta: Matheus |
| **Pré-release de teste** | `test-build`, com `victory.exe` e `BRA.VIce.exe`. A `latest-build` (runtime) e a `launcher-v1` (lançador) são dos jogadores |
| **Guia do teste** | `TESTE-LEIA.md`, na raiz da branch `teste` |
| Principal local | `D:\Hack\Matport_vi_Nvidia`. Ligado ao git, mas parado no commit `1fa89f3`, 68 commits atrás do GitHub |
| Teste local antigo | `D:\Hack\test_Matport_vi_Nvidia`. O mod menu nasceu aqui e já foi para o repositório |
| Upstream 41adb55 | `D:\Hack\test3_Matport_upstream_2026-11-29`. Compilado, nunca medido |
| Backups | `Matport_vi_Nvidia_MELHOR-2026-11-28`, `Matport_vi_Nvidia_antes-2026-11-28-1910` |
| Saves | `%LOCALAPPDATA%\victory\data\7952987A\saves` |
| Opções gráficas do jogo | `%LOCALAPPDATA%\victory\data\7952987A\storage\settings\settings.xml` |
| Logs | `%LOCALAPPDATA%\victory\logs` |

## Máquinas

| | PC do Matheus | PC AMD (logs de 30/11) |
|---|---|---|
| Processador | Ryzen 5 3600, PBO ligado | Xeon E5-2666 v3 |
| Placa de vídeo | RTX 5060 8 GB, PCIe 3.0 x8 | RX 6900 XT 16 GB |
| Memória | 32 GB a 3200, XMP | 16 GB |
| Melhor configuração | Series S 720p, DLSS Desempenho, FG 2x, texturas Alta | Series S, sem DLSS: 9,3 fps de mediana |
| FPS | 10 a 11 na cidade, 17 a 18 em lugar fechado | Em torno de 9 |

## O que entrou na branch `teste` (último commit `0599839`; a CI do lançador e do runtime passou e a `test-build` já tem `BRA.VIce.exe`, `victory.exe` e o `.sha256`)

**Nada disto foi testado em jogo ainda.** Compilação, clippy, a política de arquivos e os testes passam (294 do tradutor de shaders e cerca de 40 da GPU, dos cheats e do carregador).

| Mudança | Arquivos | Como desligar |
|---|---|---|
| Mod menu F11 com cheats, mais nunca procurado, procurado máximo e auto-conserto | `victory-gpu/src/cheats.rs`, `host/menu.rs`, `victory-hle/src/title_cheats.rs`, `cheat_util.rs`, `victory-loader/src/{queue_hook,settings_hook,patch_code,tls}.rs`, `apps/victory/src/run.rs` | Desligado por padrão. Liga com `-Cheats` ou com o interruptor do lançador |
| Índice dos escritores (planejamento das etapas da placa, ~11 ms por frame) | `host/card_steps.rs` | `VICTORY_HOLDER_INDEX=0` |
| Memória de envio em passos de 64 MB (falta de memória na AMD) | `host/send.rs` | Não tem chave |
| AMD: sem DLSS, sem geração de quadros e sem Streamline quando não há placa NVIDIA | `scripts/play-foxhound.ps1` (bloco "Matport: which maker's card") | `VICTORY_GPU_VENDOR=nvidia` força o caminho NVIDIA |
| Luz da água ligada por padrão, com a forma exata para as ondas de 32 | `victory-shader/src/emit/mod.rs` (`with_exact_waves`), `victory-gpu/src/shader_cache.rs` | `VICTORY_WAVE_EXACT=0`. F1 → WATER LIGHT OFF |
| Luz atrás de superfícies translúcidas (ScarlettPort #222) | `ambient.rs`, `draw.rs` | `VICTORY_TRANSLUCENT_BACKLIGHT=1` |
| F1 e F11 com visual novo: blocos atrás do texto e barra rosa | `host/menu.rs` (`Palette`, `blocks`) | Não tem chave |
| Um clique para jogar: prepara os shaders uma vez por versão, driver e opções | `play-foxhound.ps1` (`matport-preload-ok.txt` no cache) | `-NoAutoPreload` ou `VICTORY_AUTO_PRELOAD=0` |
| Runtime segue o `runtime-tag.txt` (`test-build` nesta branch) | `scripts/get-victory-binary.ps1`, `runtime-tag.txt` | **Ao levar para a `main`: apague o `runtime-tag.txt` ou ponha `latest-build` nele** |
| Lançador BRA VIce 3 no estilo NexoriaMods (só o visual): barra de ícones, abas em cima com o idioma, card "Pronto para jogar" com JOGAR e etapas (Preparar, Shaders, Jogar), card de arte com aviso, versão e linha de status (placa, runtime, shaders); seletor Series X/S; interruptor do mod menu | `launcher/MainForm.cs`, `GameEntry.cs`, `MatportLauncher.csproj` (v3.0.0, sem o aviso WFO1000) | Não tem chave |
| Acentos do lançador clássico corrigidos | `tools/launcher/MatportLauncher.cs` | Não tem chave |
| CI publica `test-build` a partir da `teste`; clippy e política corrigidos (a CI da `main` já falhava) | `.github/workflows/*`, `xtask/src/policy.rs` | Não tem chave |

## Checklist da próxima sessão

1. [ ] Ver se a CI da `teste` passou e se a `test-build` tem `victory.exe` e `BRA.VIce.exe`.
2. [ ] Testar com o trajeto de sempre: andar, carro, batida, ponte e lago.
   - Na primeira vez, a preparação dos shaders roda antes do jogo. Na segunda, não pode rodar.
   - **Água:** os blocos pretos sumiram? Medir o FPS perto da água (a luz da água custava ~15 ms de GPU).
   - **F1:** fica legível com o jogo aparecendo por trás?
   - **F11:** fazer backup dos saves e depois testar clima, hora, curar, consertar, nunca procurado e auto-conserto. No log, procurar `title queue` e `title settings`.
   - **FPS:** comparar com 10,4–11,3. Ver a linha "card steps" no log para conferir o índice.
3. [ ] **AMD:** pedir ao colega um teste com Series S e sem DLSS. O erro 0x8007000E deve sumir.
4. [ ] Abrir o BRA VIce 3 da `test-build` e ajustar o visual. Ele compilou na CI, mas ninguém viu a janela ainda.
5. [ ] Se tudo der certo, abrir um PR da `teste` para a `main`, trocando o `runtime-tag.txt`.
6. [ ] Medir o upstream 41adb55 (`test3`). Ele traz ~30 PRs de desempenho que ainda não estão no repositório.

## O que já foi testado e não serviu

- **Pioraram ou não ajudaram:** `PORT_CONSTANTS`, `PLACED_AHEAD`, `FETCH_CHECK`, `THIN=0`, `ASK_EARLY`, `GUARD_HOT`, `FAULT_UNLOCKED`, `JOIN_PARTS=24` e texturas Baixa.
- **DexNom (AMD):** é outra base, com cerca de 1 fps. O FSR 4 dela não encaixa sem reescrever a apresentação.
- **Belobug 28/11** (`D:\Downloads\VIctory-NV-2026-11-28.rar`):
  - Já trazido: o índice dos escritores e a forma exata da água.
  - Fica de fora por ser da arquitetura dele: `SUBMIT_REUSE`, `WINDOW_BUDGET_MB` e pacotes maiores.
- **Trainer:** teletransporte, munição infinita, super pulo e noclip precisam de engenharia reversa de cada função do jogo.

## Regras combinadas

- **Pastas:** testes primeiro numa cópia ou branch. Para promover, faça backup e depois copie.
- **Pipelines:** não pré-compilar sem pedir. A preparação automática no JOGAR foi pedida em 30/11.
- **Downloads:** nunca rodar instaladores baixados. Extrair só numa pasta de rascunho e ler sem executar.
- **Cheats:** desligados por padrão; ligam só pelo lançador.
- **Comparações de FPS:** só valem com o mesmo trajeto. Conferir no log `MENU_DLSS`, `FRAMEGEN` e `ROOM`.
