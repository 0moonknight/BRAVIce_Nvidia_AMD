# BRAVIce - Caminos v1.0

Community port layer for the Xbox Series build of GTA VI on Windows PCs, for **NVIDIA and AMD Radeon** cards, with the **BRA VIce** launcher.

**Download:** [BRAVIce - Caminos v1.0](https://github.com/0moonknight/BRAVIce_Nvidia_AMD/releases/tag/caminos-v1.0). Baixe o lançador `BRA.VIce.exe` e o pacote `BRAVIce-Caminos-v1.0.zip`. O tutorial completo está em [LEIA-ME-PRIMEIRO.md](release/CAMINOS.md).

## BRAVIce - Caminos v1.0

Release montado a partir da branch `main`, com runtime Windows, lançador independente, configurações iniciais solicitadas e tutorial de instalação. O código-fonte continua disponível neste repositório.

## Motores de desempenho e estabilidade

O BRAVIce reúne vários subsistemas que trabalham em conjunto. Eles não são um único “modo turbo”: cada motor reduz um tipo diferente de custo ou evita uma classe de falha.

### 1. Motor de streaming e integridade de texturas
- A fila de uploads acompanha os slots e só libera uma textura depois que a cópia para a GPU terminou, evitando mostrar um recurso ainda incompleto.
- A rechecagem persistente cobre texturas bindless alteradas depois do primeiro envio; a checagem de aliases acompanha páginas de memória que podem ser escritas por outro endereço do jogo.
- O caminho de read-back devolve à memória do jogo os resultados de texturas que os shaders de computação também precisam ler pela CPU.
- O sistema de uploads antecipados (`BRAVICE_UPLOAD_AHEAD`) pode preparar texturas em uma fila de cópia separada. É opcional e vem desligado por padrão.
- O BRAV LOD Streaming mantém níveis menores como fallback sob pressão de VRAM. Esta parte continua em desenvolvimento e não deve ser confundida com uma garantia de melhoria em todos os cenários.

### 2. Motor de tradução e cache de shaders
- Traduz os contêineres de shaders do Xbox para shaders aceitos pelo Direct3D 12 do PC.
- O cache por conteúdo evita repetir traduções idênticas; quando a entrada ou a versão efetiva muda, ela é traduzida novamente.
- A manutenção opcional do cache (`BRAVICE_SHADER_CACHE_DAYS=N`) remove em segundo plano entradas que não são usadas há pelo menos N dias. O padrão continua sendo não apagar automaticamente; use um valor maior que zero para ativar. Arquivos temporários e entradas sem idade confiável são preservados.
- As correções de wave/quad, derivadas, sombras, água e leitura de recursos ficam no tradutor e nos caminhos específicos do jogo. Algumas correções ainda exigem validação visual em jogo, conforme indicado nas notas.

### 3. Motor de aquecimento de pipelines
- O preload traduz shaders e prepara pipelines antes da sessão.
- O modo warm reaproveita o histórico de pipelines usados e verifica a saída traduzida e o estado gráfico efetivo antes de decidir o que precisa ser recriado.
- A primeira execução após uma mudança relevante pode demorar mais; execuções seguintes reaproveitam o cache.

### 4. Motor de submissão, relay e paralelismo
- Separa a preparação das listas de comandos do envio à GPU, permitindo preparar trabalho enquanto outra submissão está em andamento.
- O perfil padrão mantém até dois presents na fila (`BRAVICE_SUBMIT_FRAMES=2`) e usa espera tardia em estágio 3 (`BRAVICE_LATE_WAIT=3`) junto do relay; isso permite sobrepor a gravação do próximo quadro à execução do anterior. O custo é um quadro adicional de latência e o benefício depende de a CPU conseguir alimentar a GPU.
- Divide tarefas de cópia, atualização de descritores e verificações de memória entre trabalhadores, reduzindo gargalos concentrados na thread principal.
- O retorno de escritas da GPU à memória do jogo (landing/relay) usa até quatro trabalhadores por padrão em CPUs com 12 ou mais processadores lógicos; em CPUs menores mantém a proporção conservadora anterior. `BRAVICE_LAND_THREADS=1..16` permite comparar configurações. O ajuste busca reduzir o tempo de CPU gasto no retorno de dados, mas o ganho de FPS depende da cena e precisa ser medido.
- Os caminhos de cópia e comparação usam blocos menores, índices e operações vetoriais quando aplicável. Os ganhos medidos variam conforme a cena e o hardware.

### 5. Motor de memória de GPU e orçamento de VRAM
- Acompanha o orçamento de memória informado pelo DXGI, controla filas e pools de upload e evita expor slots antes da conclusão das cópias.
- O gerenciamento de buffers e o controle de admissão procuram preservar espaço para DLSS/Frame Generation quando esses recursos estão ativos.
- Em placas com 8 GB, a pressão de VRAM ainda pode limitar texturas e estabilidade; Series S e Frame Generation desligada são escolhas conservadoras.

### 6. Cache de arquivos e streaming em SSD
- O cache opcional de streaming pode guardar dados já descompactados em `%LOCALAPPDATA%\\bravice\\ssd-cache`, reduzindo trabalho repetido de CPU em sessões posteriores.
- O cache de arquivos do Windows e os caches do port ficam fora do repositório, junto dos dados locais do usuário.

### 7. Compatibilidade gráfica NVIDIA e AMD
- O backend usa Direct3D 12 no Windows e seleciona o caminho de upscaling conforme os recursos disponíveis.
- NVIDIA pode usar DLSS Super Resolution e DLSS Frame Generation nas placas compatíveis.
- AMD/Intel podem usar FidelityFX/FSR quando o provedor e o hardware oferecem suporte. FSR 3 Frame Generation é 2x e tem requisitos próprios descritos neste README.

### Perfis de compilação

- `cargo build --profile fast --locked -p bravice`: compilação rápida para desenvolvimento, sem LTO.
- `cargo build --release --locked -p bravice`: build final com LTO completo e otimização entre crates. A compilação e a etapa de link podem demorar mais e consumir mais memória.
- `cargo build --profile diag --locked -p bravice --features diagnostics`: build de diagnóstico separado, sem substituir os artefatos do perfil release.

O perfil `fast` não é o perfil recomendado para comparar FPS. Faça medições com `release`, usando a mesma rota, configuração e driver.

**Importante:** “implementado no código”, “ativado por padrão” e “validado visualmente em jogo” são estados diferentes. As notas de cada recurso indicam quando ainda falta validação; não há promessa de FPS fixo nem de ausência total de artefatos em toda GPU.

## Cache no SSD e VRAM liberada a tempo (30/11/2026, no runtime de `latest-build`)

| Mudança | O que faz | No F1 |
|---|---|---|
| **Cache do streaming no SSD** (`BRAVICE_SSD_CACHE=1`) | Os blocos de cenário que o jogo descompacta (zlib/BCPack) ficam salvos já prontos em `%LOCALAPPDATA%\bravice\ssd-cache` (até 16 GB, `BRAVICE_SSD_CACHE_GB`). Da segunda vez em diante são lidos direto do SSD, sem gastar o processador. Melhor em SSD NVMe. A cada 30 s o log diz quanto veio do SSD | SSD CACHE (STREAMING) |
| Limpeza da VRAM pela mesma conta da fila de texturas (de trustno1-coder/VIctory-NVIDIA #3829) | **Desligada por padrão** (pode liberar texturas cedo demais). Em placas de 8 GB a fila para em "sem vaga" e a limpeza não começa; `BRAVICE_SLOT_EVICT_KEPT=1` liga para testar | Desligada |
| Slot de textura conferido antes de ser liberado (de VIctory-NVIDIA) | Uma textura que ocupou o slot nesse meio-tempo não some da tela | Automático |
| Duas correções de tradução de shaders (de VIctory-NVIDIA) | Palavra empacotada gravada nos 4 canais; conversão de float para inteiro sem arredondar duas vezes | Automático |

Os shaders mudaram: o primeiro JOGAR depois desta atualização prepara os shaders de novo (uma vez só).

### BRAV LOD Streaming (em desenvolvimento)

O caminho de textura mantém níveis menores como fallback quando a VRAM fica pressionada e só volta aos níveis completos quando há orçamento disponível. A troca do descritor continua condicionada à conclusão do upload, para não expor uma textura incompleta.

Nesta branch de desenvolvimento, a política de admissão reserva **mais 256 MiB** para DLSS/Frame Generation quando o orçamento DXGI real fica entre 6 e 8 GiB (classe de placas anunciadas como 8 GB). A reserva adicional só vale quando já existe uma reserva de upscaler configurada; não é aplicada a placas menores ou maiores e não altera resolução, DLSS, frame generation nem shaders. O objetivo é evitar que os uploads de mips reduzidos ocupem o espaço que o upscaler precisa alocar fora dos pools do BRAVIce.

O controle usa o orçamento local informado pelo DXGI, não a VRAM nominal da placa. O ajuste ainda precisa de A/B em jogo na RTX 5060: menos pressão de VRAM é esperado, mas o ganho de FPS e a ausência de artefatos precisam ser medidos antes de integrar ao `main`.

#### Texturas pretas: rechecagem de streaming e aliases

A fila de texturas já refaz slots quando a memória é mapeada ou recebe notificações do runtime. A correção adicional nesta branch cobre dois casos que podem escapar dessas notificações: texturas bindless alteradas muito depois do primeiro upload e texturas cujas páginas são pintadas por outro endereço/alias.

- Após a sequência de verificações em 4, 12, 40, 120 e 400 frames, texturas bindless continuam sendo conferidas a cada 300 frames por padrão. Uma diferença no fingerprint agenda novo upload apenas para a textura alterada. Configure `BRAVICE_HEAP_RECHECK_EVERY=0` para desligar essa verificação tardia.
- Quando uma textura já enviada muda e suas páginas também aparecem por outro endereço do jogo, ela passa a ser rechecada a cada 8 frames por padrão. O endereço é lembrado para que outros slots que mostrem a mesma memória também usem o intervalo curto. Configure `BRAVICE_PAINTED_EVERY=0` para desligar esse acompanhamento, ou outro número até 120 para ajustar o intervalo.
- A tabela de endereços lembrados é limitada a 4.096 entradas. O mecanismo não força reuploads a cada quadro: primeiro compara um fingerprint de 48 KiB e só refaz o upload quando encontra diferença.

A rechecagem periódica e o acompanhamento de aliases foram adaptados de [ProjectLeonida/mandy](https://github.com/ProjectLeonida/mandy); o fluxo de slots bindless foi comparado com [VIctory-NVIDIA-Lite](https://github.com/Dipuuu111/VIctory-NVIDIA-Lite). A validação final ainda depende de testes no jogo: especialmente cenário distante que fica preto ao aproximar, materiais de personagens e estabilidade do frametime.

## v3.3.0: otimização (30/11/2026)

**Revertidas em 30/11 à tarde** (o cenário voltou a apresentar falhas em jogo): reconferir texturas (TEXTURE RECHECK volta a ON), espera de 500 ms por shader novo, cópia de tudo no relay (SKIP UNCHANGED LANDINGS OFF) e texturas do streaming olhadas a cada frame (STREAMED TEXTURE LOOKS EVERY FRAME). As demais continuam ligadas. Cada uma pode ser ligada de novo no **F1** para testar.

As opções podem ser trocadas no **F1** (valem no próximo início):

| Mudança | O que faz | No F1 |
|---|---|---|
| Sem reconferir texturas já enviadas (`BRAVICE_HEAP_RECHECK=0`) | Menos preparo por frame (upstream #3505: 44 → 29 ms numa RTX 4060 Laptop) | TEXTURE RECHECK |
| 2 frames na fila (`BRAVICE_SUBMIT_FRAMES=2`) | A CPU prepara o próximo frame enquanto a GPU desenha (+1 frame de atraso) | FRAMES QUEUED AHEAD |
| Afinidade das threads do jogo deixada ao Windows (`BRAVICE_TITLE_AFFINITY=ignore`) | As threads do jogo deixam de se amontoar em poucos núcleos (upstream PR 3635) | GAME THREAD PLACEMENT |
| Threads auxiliares acima do normal (`BRAVICE_HELPER_PRIORITY=1`) | Ajudantes acordam e rodam antes | HELPER PRIORITY |
| Espera de 16 ms por shader novo (`BRAVICE_PIPELINE_WAIT_MS=16`) | Sem travadas longas quando um shader novo compila | NEW SHADER WAIT |
| Sem copiar de novo o que não mudou (`BRAVICE_LAND_SKIP=1`) | Menos trabalho na thread do relay | SKIP UNCHANGED LANDINGS |
| Texturas olhadas pelo tempo de frame, até 350 ms (de eikkapine/victory-amd) | Texturas do streaming deixam de ficar cinzas ou faltando por 13–18 s | STREAMED TEXTURE LOOKS |
| Cache de arquivos do Windows nos pacotes do jogo (de victory-amd) | Carregamentos e streaming mais rápidos depois da primeira vez | FILE CACHE |
| Pool de buffers de envio e pool morno sob pressão de memória (de victory-amd) | Menos buffers novos criados por frame; menos travadas com 16 GB de RAM | Automático |
| Correção de travamento no Windows 10 (`0x80000003`, de victory-amd) | Uma verificação de depuração do jogo vira `nop`; os bytes são conferidos antes | Automático |

**Atualização automática do runtime:** ao clicar em JOGAR, o script compara o `bravice.exe` com o publicado (SHA-256) e baixa de novo quando há versão nova. Um runtime compilado no próprio PC não é tocado.

## Ajude o projeto  ·  Support the project

O projeto é feito por voluntários. Se ele te ajudou, um Pix de qualquer valor ajuda a continuar. O QR code está na tela inicial do BRA VIce, em **Ajude o projeto**.

- **Chave Pix (aleatória):** `4f1a7875-34b0-4164-bbb6-6e131071a20d`
- **Pix copia e cola:**

```
00020126580014br.gov.bcb.pix01364f1a7875-34b0-4164-bbb6-6e131071a20d5204000053039865802BR5922MATHEUS SOARES DE MELO6006BRASIL62070503***63042C2C
```

## What's new (2026-11-30)

Full notes, in Portuguese, are in [TESTE-LEIA.md](TESTE-LEIA.md).

- **F11 mod menu (trainer).** Off by default; turn it on per game in BRA VIce or with `play-foxhound.ps1 -Cheats`. It runs the game's own functions, each checked byte by byte first:
  - heal and god mode;
  - clear wanted, wanted +1/−1, never wanted and max wanted;
  - repair vehicle and vehicle auto-repair;
  - next weather and time of day;
  - cheat vehicles;
  - cash.

  Back up your saves first.
- **AMD Radeon.** On a PC with no NVIDIA card, DLSS, frame generation and Streamline stay off. Large submissions no longer ask for twice the upload memory they need: a 2 GiB request failed with `0x8007000E` on 16 GB of RAM. With 16 GB, use Series S.
- **Water volumetric lighting on wave32 GPUs.** The fix combines the exact paired form of the two tiled-light shaders, preservation of the scalar-controlled slice-loop skip, wave-wide translation for `CS_TransmissionVolumetrics_VolumePortalsOnly`, and one-slot-per-lane allocation in `CS_TransmissionVolumetrics_GenerateTiles`. The tile rewrite is guarded by the exact game-container digest and shader bytecode fingerprint. `BRAVICE_WATER_TILE_SLOTS=0` disables only that rewrite; `BRAVICE_WAVE_LOOP_SKIPS=0` disables the kept-loop retry. F1 → WATER LIGHT OFF remains a diagnostic fallback and makes the water darker.
- **Pixel helper lanes in shadows and derivatives.** Pixel-shader first-lane reads use each helper lane's own value instead of `WaveReadLaneFirst`, matching the console's whole-quad execution and preventing helper-only waterfall loops from losing samples at triangle edges. Enabled by default; `BRAVICE_HELPER_OWN=0` is a diagnostic rollback. The shader cache includes this switch. This source-level fix still needs visual validation in the game.
- **Pipeline warming checks translated output per pipeline.** The warm-done cache fingerprints each pipeline's translated shader output and graphics state, plus the GPU driver, adapter and executable. A translator update therefore requires translating/reading the shader cache to compare outputs, but only pipelines whose effective host inputs changed are sent through driver pipeline creation again. The global translator hash is no longer used to invalidate every completed pipeline.
- **D3D12 preflight also runs for preload/warm.** The launcher can invoke `preload` or `warm` directly, without entering `bravice play`. Those commands now check Shader Model 6.6 and, when needed, fetch Microsoft's signed D3D12 Agility SDK before any worker creates a host pipeline. This applies to AMD, NVIDIA and Intel according to the capabilities exposed by Direct3D 12, not by a vendor-name special case.
- **Faster planning.** Card-step planning finds the writers through an index (`BRAVICE_HOLDER_INDEX`, `=0` turns it off).
- **Translucent surfaces.** Without ray tracing, their back-light is cleared, so it no longer glows violet through walls (`BRAVICE_TRANSLUCENT_BACKLIGHT=1` restores the game's).
- **F1 and F11.** They are drawn as blocks behind the text, so the game shows between them.
- **BRA VIce 3.** New layout and one-click PLAY: [see below](#bra-vice-3-desktop-launcher).

> **Reporting a problem?** Please attach **both** logs from the run that went
> wrong. Without them we can only guess. Paste `%LOCALAPPDATA%` into the address
> bar of File Explorer to get there.
>
> 1. **The play log**, in `%LOCALAPPDATA%\bravice\logs\`: the newest
>    `bravice-nvidia-play-<date>-<time>-<number>.log` (from `bravice.exe`) or
>    `bravice-nvidia-<date>-<time>.log` (from the script launcher). The window
>    shows its path at the start, on the line `Log: ...`.
> 2. **The crash log**: `%LOCALAPPDATA%\BRAVIce\data\7952987A\crashes.log`, and,
>    if there is one from that run, the newest `bravice-<date>-<time>-<number>.crash.log`
>    in `%LOCALAPPDATA%\BRAVIce\data\7952987A\temp\`.
>
> Also say which GPU, Windows version (10 or 11) and release you used.

## AMD Radeon

The layer runs on AMD cards through Direct3D 12, as on NVIDIA. Nothing has to be switched by hand: the launcher and `scripts/play-foxhound.ps1` detect the card. A PC with any NVIDIA card keeps the NVIDIA path; `BRAVICE_GPU_VENDOR=nvidia|amd|intel` forces one. On AMD and Intel, the launcher uses
AMD FidelityFX for PC instead of trying to load NVIDIA Streamline:

- **FSR 4.1.2** is selected when the installed FidelityFX SDK and driver advertise it
  for the host GPU. Otherwise the SDK's **FSR 3.1** provider is selected.
- The quality setting in the launcher (Quality, Balanced, Performance or native AA)
  is passed to the AMD upscaler. Legacy settings that saved DLSS as `off` are
  migrated to FSR Quality on AMD/Intel so an old NVIDIA-only setting does not
  silently disable the AMD path.
- **FSR 3 frame generation** can run on AMD/Intel without DLSS upscaling, using
  the same FidelityFX upscaling pass for its depth and motion vectors. It is 2x.
- The official AMD DLLs are downloaded on demand from AMD's FidelityFX SDK,
  checked for AMD's Authenticode signature, and kept outside the repository.
  Set `BRAVICE_FSR_PC=0` before launching to opt out and use the game's own
  upscaler instead.

| | AMD Radeon |
|---|---|
| Tested hardware | RX 6900 XT 16 GB, Xeon E5-2666 v3, 16 GB RAM (logs of 2026-11-29/30); FSR 4 selection still depends on the GPU/driver provider list |
| Upscaling | AMD FSR 4.1.2 where offered; otherwise FSR 3.1 |
| Frame generation | AMD FSR 3, 2x |
| Wave size | Native 64-lane waves: the 32-lane pairing that NVIDIA needs does not apply |
| Recommended profile | **Series S**, textures High. It gave the steadiest run, 9.3 fps median in the city |
| 16 GB of RAM | Use Series S. Series X 1440p ran out of upload memory (`0x8007000E`). Since 2026-11-30 a large submission asks only for what it needs, not the next power of two |

If the game stops with `0x8007000E` or "host command list did not close", send both logs (see the top of this page) and say how much RAM the PC has.

## Frame generation: what your card supports

| Your card | Frame generation | Limits |
| --- | --- | --- |
| GeForce RTX 40 and RTX 50 | **DLSS frame generation** | 2x on RTX 40; more than 2x (up to 6x) needs an RTX 50 |
| GeForce RTX 20 and RTX 30 | **AMD FSR 3 frame generation** (or DLSS MFG through the optional third-party MFG Unlocker mod) | FSR 3: **2x only**. DLSS Super Resolution upscaling remains available. NVIDIA's native DLSS Frame Generation requires RTX 40 or later |
| AMD Radeon and Intel | **AMD FSR 3 frame generation** | FSR 4.1.2 upscaling where offered, otherwise FSR 3.1; frame generation is 2x and does not need DLSS |
| Other cards without DLSS upscaling | **No supported frame-generation backend** | FSR 3 in this port requires DLSS upscaling; it is not enabled just by selecting Series S |

- **At every start the game tells you** which one your card runs, and why
  not if it can't, at the top of the picture for the first 30 seconds (and
  in the console window).
- **F1 menu, FRAME GEN TYPE**: AUTO (DLSS where the card has it, else FSR 3),
  DLSS, or FSR 3 (also on an RTX 40/50, if you prefer it). FRAME GENERATION
  switches it off or on.
- FSR 3 needs DLSS Super Resolution upscaling on **both Series X and Series S**.
  Series S is only a console/resolution profile, not a restriction on which
  frame-generation backend can be selected. FSR 3 is 2x only. It needs AMD's
  FidelityFX DLLs (`amd_fidelityfx_loader_dx12.dll` and
  `amd_fidelityfx_framegeneration_dx12.dll`, about 30 MB). They are AMD's and
  not part of this program. On RTX 20/30 in Auto mode, or whenever FSR 3 is
  explicitly selected, the launcher prepares them from AMD's official SDK;
  `bravice.exe get-fsr` does it later, and `Get-AMD-FSR.cmd` does it for the
  script launcher. The NVIDIA downloader verifies that every required DLL has a valid Authenticode signature from NVIDIA; files that fail verification are deleted and rejected. A `fidelityfx` folder next
  to `bravice.exe`, or `BRAVICE_FIDELITYFX_DIR`, works too.

## Quick start: how to run it

**The easy way: one file, nothing to build**

1. Check the [BRAVIce_Nvidia_AMD releases](https://github.com/0moonknight/BRAVIce_Nvidia_AMD/releases). If no packaged release is available yet, build the project from source using the instructions below.
2. Put it into the folder of **your own dump** of the title's Xbox Series
   build v1.0.2.1, next to `game_scarlett_master.exe`.
3. Double-click it. Windows may say the publisher is unknown (the file is not
   signed): "More info", then "Run anyway".

- The first start asks once whether to download NVIDIA's DLSS and frame
  generation files (about 70 MB) from NVIDIA's own GitHub. They are NVIDIA's
  and are not part of this program; say no and the game still runs, with its
  own upscaling and no frame generation.
- Settings, saves, caches, logs and NVIDIA's and AMD's files are kept under
  `%LOCALAPPDATA%\bravice`. The one exception is on Windows 10. Its own Direct3D 12
  stops at shader model 6.5, and the game's translated shaders need 6.6. Without
  6.6 the game shows a black screen and closes within seconds. So the first start
  there offers to fetch Microsoft's newer Direct3D 12 runtime (the D3D12 Agility
  SDK, `D3D12Core.dll`, about 22 MB from nuget.org). It goes into a `D3D12`
  folder beside `bravice.exe`. `bravice.exe get-d3d12` does the same by hand.
  The file is checked against Microsoft's signature and the tested SHA-256.
  Windows 11 keeps using its own runtime. A `D3D12` folder that is already
  there, for example from a repack or another guide (1.618, 1.620), is used
  at the version of its `D3D12Core.dll`. Before v2026.11.27.6 that version
  had to be 1.614, or Windows refused Direct3D 12 with `0x887E0003` (the
  fix in .4 and .5 did not take effect).
- C: drive full? Set `BRAVICE_HOME` to another folder, once, in a command
  prompt: `setx BRAVICE_HOME D:\bravice`. Then start bravice.exe from a new
  window. Settings, saves, caches, logs and the downloads all go there
  instead of `%LOCALAPPDATA%\bravice`. To keep what you have, move that
  folder's contents there first.
- You need Windows 10 or 11, 32 GB of RAM or more, an SSD and an NVIDIA
  GeForce RTX card with a recent driver. This repository and its releases
  contain no game files.
- **The first start of each new version restarts by itself once.** A new
  `bravice.exe` runs at about 14 fps on its first start, and normally from then
  on. So the first start plays about 20 seconds, says so at the top of the
  picture, and starts the game again. It doesn't happen again for that version
  (a mark is kept in `%LOCALAPPDATA%\bravice\warmed`).
- <a id="mfg-unlocker"></a>**RTX 20 and 30 cards: DLSS multi frame generation
  (MFG) works through the [MFG Unlocker](https://github.com/dashdogy/MFG-Unlocker)
  mod.** The fork supports loading it, but the mod is someone else's: it is not
  made or supported by NVIDIA (whose DLSS frame generation is for RTX 40 and
  later) or by this fork, and we have not tested it on an RTX 20 or 30
  ourselves. It is an option, off by default: **F1, MFG UNLOCKER, ON**, then
  restart. On, the next start
  downloads it by itself from the mod's own GitHub release (v1.7.2, about 5 MB,
  checked against the SHA-256 its author published) into
  `%LOCALAPPDATA%\bravice\mfg-unlocker`, and every start loads it. Nothing is
  renamed or copied. On an RTX 20 or 30 the first start also asks once (No unless
  you type y). `bravice.exe get-mfg` downloads it by hand. The mod writes its own
  `RTXMFG-...` logs and settings beside `bravice.exe`, and Backspace opens its
  menu. The start's notice says "UNLOCKED BY A MOD" and the log says it was
  loaded. If the game crashes or frame generation fails, turn it off in F1 (or
  add `BRAVICE_MFG_UNLOCKER=` to `%LOCALAPPDATA%\bravice\bravice-settings.txt`).
  FSR 3 frame generation (2x) is the fully supported way on those cards. A
  `winmm.dll` copy of the mod beside `bravice.exe` still works too.

## Included launchers

The repository includes several Windows launchers for different configurations:

| Launcher | Behavior |
|---|---|
| `Jogar.cmd` | Starts `scripts/play-nvidia.ps1` and uses the settings saved through the in-game F1 menu. |
| `Jogar-SeriesS-720p-teste.cmd` | Starts the Series S profile with DLSS disabled, using the title's own upscaler. |
| `Jogar-SeriesX-1440p-DLSS-FG.cmd` | Starts Series X at 1440p with DLSS Performance and 2x frame generation. |
| `PLAY_FRAMEGEN.cmd` | Opens the dedicated DLSS and frame generation profile menu. It also accepts modes 1-6 or the `check` argument. |
| `Play-BRAVIce.cmd` | Starts the separate Pareto-residency runner. It requires the game path and a built or extracted runner executable. |

The desktop Matport launcher passes the selected DLSS mode directly to the play script, so an older `BRAVICE_MENU_DLSS=off` saved in `bravice-settings.txt` cannot silently override a DLSS mode selected in the desktop launcher. The script launcher still uses the saved F1 choice unless `-Dlss` is supplied.

The launchers are convenience entry points, not guarantees that every profile will work on every GPU. Check the script output and logs when troubleshooting.
**In the game**

- **F1** brings up the settings menu (arrow keys pick and change, Enter does
  it): DLSS, frame generation, frame rate cap and more.
- **F3** shows the stats panel (frame rate, frame generation, draws, GPU and
  memory numbers).
- **F11** opens the mod menu, if it is turned on for the game in the launcher (`-Cheats`).

**Building from source (developers only)**

Only this optional development path requires [Rust](https://rustup.rs) and the
[Visual Studio Build Tools](https://visualstudio.microsoft.com/visual-cpp-build-tools/)
with "Desktop development with C++". Normal players use the prebuilt runtime
automatically. To build from source in PowerShell:

```powershell
git clone https://github.com/0moonknight/BRAVIce_Nvidia_AMD
cd BRAVIce_Nvidia_AMD
cargo build --release --locked -p bravice
.\Get-NVIDIA-DLSS.cmd
powershell -ExecutionPolicy Bypass -File scripts\play-nvidia.ps1 -Exe 'D:\victory-data\game\game_scarlett_master.exe'
```

Put the path to **your** `game_scarlett_master.exe` in the last line. You can also omit `-Exe`: the launcher will ask for the executable on the first run and save the selection in `game-path.txt` for later starts. The launcher builds the layer on the first start when the executable is missing. It runs the release build before downloading NVIDIA's DLSS files.

Options, requirements in full and the details are under
[How to run it](#how-to-run-it).

**BRAVIce_Nvidia_AMD** is a Brazilian community port of the VIctory project for NVIDIA and AMD graphics cards. It incorporates source code, fixes, research and techniques from several community projects. The hardware targets are NVIDIA RTX and AMD Radeon RX 6000/7000 cards with **8 GB of VRAM or more**; actual compatibility and performance depend on the GPU, driver, game settings and available memory.

> **This repository contains source code, but no game dump or proprietary game assets.** You need your
> own legally obtained copy of the title. It is not affiliated with or endorsed
> by the title's developer or publisher, nor by NVIDIA. See
> [docs/asset-policy.md](docs/asset-policy.md).

## Built from many projects and extensive testing

BRAVIce_Nvidia_AMD builds on work shared by several developers and community projects. Its development draws on source code, fixes, research, rendering techniques and supporting tools from the VIctory ecosystem and related projects. The acknowledgements below identify the projects whose work forms part of this technical foundation.

This repository was created from a source snapshot. **The upstream Git commit history was not imported**, so this project does not claim upstream commits or pull requests as commits or contributions made in this repository.

### What this fork brings

Not one fix but a long line of them: days of work, much of it around the clock,
across the codebases and multiple hardware configurations. Each fault was
investigated towards its cause before the next build. In rendering, in speed,
in image quality and in simply being able to play the game:

**Rendering fixes**

- **Draws no longer skipped on NVIDIA.** NVIDIA caps the view heap below what
  the title asks for; thousands of draws a frame were dropped, the screen
  rarely updated and the character jumped from place to place. The pool of
  descriptor slots was reworked until almost none were.
- **Menus, loading screens and subtitles on Series S**, black until then (the
  interface plane laid over the game), and **faces that move** (their network
  carried through as integers): ported from fxceless's pull requests 1189 and
  927 and made to work on this card.
- **The intro video without flicker**: its frames came out of order.
- **Black blobs gone**: a single bad number from a shader, spread by blur and
  the upscaler into patches on faces and in the air, is caught where it is
  written.
- **White, hazy rooms explained and tamed**: the title's ray tracing was
  running with its structure builder off, so every ray missed. Which passes
  can be left out without filling the picture with rainbow glitter was worked
  out pass by pass.
- **The ray-tracing structure builder running on NVIDIA**, on CGBJ's renderer:
  the draws dropped for it went from thousands a frame to one.
- **White-outs with black holes further into the game** followed up in frames
  captured in play: thousands of draws a frame were being dropped there for
  that same missing structure.

**Speed**

- **Memory compares moved to the card**: 11 to about 22 frames a second on the
  base of the time.
- **Settings measured, not guessed**: one switch at a time, on the same scene,
  run after run.
- **The base itself chosen by measurement**: the same rooms went from 15-17
  frames a second to 26-30, at a higher resolution.
- **The 30 frames a second were the title's own frame interval**, not the
  layer's limit: found, and lifted.

**Picture and frames**

- **DLSS in place of the title's upscaler**, with its model and mode to choose.
- **DLSS frame generation with up to six frames shown for each one rendered**,
  switched and changed while playing, without a restart, once it was on at the
  start or made ready with `-FrameGenReady` (foxhound's is 2x, set at the start). By Streamline's own count it shows exactly 2, 4 and 6.
- **Why frame generation showed nothing on a full 12 GB card**, found and
  fixed: the card's memory is now shared out so that it has room.
- **The frame rate at the top left of the picture**: frames rendered a second
  and, with frame generation, frames shown (`FPS: 28.4  FG: 170.4`).

**Playing it**

- **The F1 settings menu**, in every build: DLSS, frame generation, frame rate
  cap, console profile, picture size, the light estimates and the main speed
  switches, saved to `bravice-settings.txt` and applied at the next start
  ("SAVE AND RESTART NOW" does that for you; lines marked LIVE change at once).
- **The F3 stats panel**, in every build: frame rate and frame time, frames
  shown with frame generation, draws, how busy the GPU and the submitting
  thread are, copies, RAM and VRAM. The menu switches it too.
- **Open water without dark blocks.** Two of the title's water light programs
  run on 32-lane cards only in a form that left whole tiles of the sea dark
  (around boats, along shores, under bridges) and cost about 15 ms of the
  card a frame. They are left out there: no blocks and 30 fps instead of 25
  on the first boat ride (RTX 5070), with water that is darker and bluer.
  WATER LIGHT in the menu (`BRAVICE_WATER_LIGHT=1`) runs them again.
- **One command to play**: the launcher builds the layer the first time and
  applies what the menu saved.
- **`Get-NVIDIA-DLSS.cmd`**: the eight NVIDIA files that are loaded, about
  70 MB, taken out of NVIDIA's 263 MB release without downloading the rest.
  NVIDIA's licence does not let a repository carry them, so they come from
  NVIDIA.

**Tested, not assumed**

- The current source tree has been validated with the project policy checks, Rust tests and release build. Individual runtime results are described separately and should not be interpreted as a guarantee for every GPU.

Where each of these is today: this fork's own code in this tree is the F1
menu, the stats panel in every build, the water light switch, frame
generation from 2x to 6x with its live switching and memory handling, the
lifted frame rate cap, the frame rate line, the launcher and the NVIDIA file
fetcher. The foxhound line carries the descriptor slots, the
compares on the card, the interface plane and the face network in its own
form. The black-blob scrub, graphics card picker and ray-tracing builder path are present in this source snapshot. The upstream Git commit history was not imported.

### The base since 2026-11-26: foxhound

The current technical base includes work from [foxhound](https://github.com/readmet3xt-lab/foxhound), licensed under GPL-3.0-or-later. Its architecture and background are documented in [docs/README-foxhound.md](docs/README-foxhound.md), with measurements and technical findings in [docs/findings.md](docs/findings.md).

The Matport repository contains the resulting source snapshot and subsequent project-specific changes. It does not contain the original foxhound Git history.

What foxhound brings:

- the Series X profile at a native 2560x1440;
- DLSS Super Resolution and DLSS Frame Generation through NVIDIA Streamline,
  loaded when the game runs (nothing of NVIDIA's is needed to build);
- an estimate of indirect light and of reflections in place of the title's ray
  tracing, and fewer stalls at scene cuts.

What this fork has on top of it is under
[What this fork brings](#what-this-fork-brings) above.

## Where it stands

**Main Matport development and test system:** AMD Ryzen 5 3600, 32 GB DDR4 and **GeForce RTX 5060 8 GB**. Most of the project's development and iterative testing were carried out on this computer. RTX 5060 test logs will be added to the repository in a subsequent update.

**Documented RTX 5070 test system (owner not identified):** Windows 11, AMD Ryzen 7 9800X3D, 64 GB RAM and **GeForce RTX 5070 12 GB**. The following measurements belong to this separate configuration: Xbox Series build v1.0.2.1, Series X profile, 2560x1440 output and DLSS Quality. Frame rates are the layer's own count, in the opening rooms.

| | |
|---|---|
| Opening rooms | mostly 26-30 frames a second rendered (33-38 ms a frame) |
| Frame generation | 2x to 6x on top of that: by Streamline's own count, exactly 2, 4 and 6 frames shown for each one rendered |
| Device losses, crashes | none in the measured runs |
| Before this base (Series S, 720p to 1080p by DLSS) | 15-17 frames a second in the same rooms |

**Separate RTX 5070 Gaming OC test system:** AMD Ryzen 5 7500F, 32 GB DDR5 6000 MHz CL30 XPG and **Gigabyte GeForce RTX 5070 Gaming OC**. A result of up to **30 FPS** was reported on this separate computer. These results must not be attributed to the RTX 5060 development PC or the unidentified Ryzen 7 9800X3D system.

**Logs for the 30 FPS test:** the corresponding logs will be published in a subsequent repository update. They are not included in the current release.
foxhound's own measurements, on an RTX 4070 SUPER, are in its README.

What is known to be wrong:

- **No ray tracing.** The title's own is off (`BRAVICE_BVH_BUILDER=1`, or the
  menu's RAY TRACING, turns it on: slow and with a broken picture on this
  base). An estimate stands in for indirect light and reflections.
- **Frame generation needs room in the card's memory.** The layer fills the
  card with textures up to its budget; with frame generation on from the start
  the launcher holds a fifth of the budget back (a little less while it is only
  ready), so a few more textures can come late. Switched on from the menu on a
  full 12 GB card it can still say that memory is past the budget; it then
  runs, perhaps unevenly.
- **Frames are only generated while the game's window has the focus**, and
  about a second passes after a change before they come.
- **The first run of every new build stutters** while the driver compiles
  pipelines (foxhound's README, *Warming up*, says how to make them ahead).
- "SAVE AND RESTART NOW" can leave the old game's process behind without a
  window; it goes when the PC restarts.
- What foxhound lists as wrong (the heat-haze pass left out, hitches in
  cutscenes) applies here too.

## How to run it

You need Windows 10 or 11 (x64), a CPU with AVX2, 32 GB of RAM or more, an
SSD, an NVIDIA GeForce RTX card with a recent driver (RTX 40 or later for frame
generation, with hardware-accelerated GPU scheduling on; more than 2x needs an
RTX 50), an internet connection for the first download, and **your own dump**
of the title's Xbox Series build v1.0.2.1 (the folder with
`game_scarlett_master.exe`). Rust and Visual Studio Build Tools are not needed
to play using the prebuilt runtime.

```powershell
git clone https://github.com/0moonknight/BRAVIce_Nvidia_AMD
cd BRAVIce_Nvidia_AMD
# Optional: pass the game executable directly with -Exe.
# The desktop launcher can ask for the game path on first use.
.\Get-NVIDIA-DLSS.cmd                        # once: NVIDIA's DLSS and frame generation files, about 70 MB
scripts\play-nvidia.ps1 -Exe 'D:\victory-data\game\game_scarlett_master.exe'
```

On first start, the launcher downloads the prebuilt Windows runtime from
this repository's rolling `latest-build` release when
`target\\release\\bravice.exe` is missing. It verifies the downloaded
executable against the published SHA-256 checksum. This means normal players do
not need Rust or Visual Studio Build Tools. If the prebuilt release is
temporarily unavailable, the launcher explains the situation; it only attempts
a local compile when Rust/MSVC are already installed. A diagnostics build
(`-Build diag`) remains a developer-only source build.

After the runtime is available, when the game launcher starts with DLSS enabled,
it automatically checks the eight required NVIDIA files and runs the downloader if needed. It obtains them directly from
[NVIDIA-RTX/Streamline](https://github.com/NVIDIA-RTX/Streamline), into
`nvidia-sdk\\` (git-ignored), and verifies their Authenticode signatures
before enabling DLSS. Later starts reuse the files and do not download them
again unless one is missing. NVIDIA's files and licences stay outside this
repository. `Get-NVIDIA-DLSS.cmd` remains available for a manual download or
repair; `BRAVICE_STREAMLINE_DIR` can point to an existing Streamline folder.

`scripts\play-nvidia.ps1` is `scripts\play-foxhound.ps1` under the name this
fork has always had; its options:

| Option | What |
|---|---|
| *(none)* | Series X profile, 2560x1440, DLSS Quality, no frame rate cap, frame generation ready but off |
| `-FrameGen`, `-FrameGenX 4` | enable frame generation; 2 to 6 frames per rendered frame (FSR 3 is 2x only) |
| `-NoFrameGen` | explicitly keep frame generation off, even if the F1 settings file has it enabled |
| `-Dlss off` / `dlaa` / `balanced` / `performance` | the title's own upscaling, or another DLSS mode |
| `-Fps 60` | a frame rate cap (30 is the title's own) |
| `-SeriesS` / `-SeriesX` | choose the console/resolution profile independently of DLSS and frame generation; Series S uses the 720p internal profile |
| `-Res 1080to1440` / `4k` | scene at 1080p upscaled by the title / the stock 3840x2160 output |
| `-FrameGenReady` | frame generation made ready but off, so the F1 menu can switch it while playing (costs frame rate: ready, frames go through Streamline's swap chain; without it, a change in F1 takes effect at the next start) |
| `-FgType auto` / `dlss` / `fsr` | which frame generation (see the top of this page); FSR 3's DLLs from `BRAVICE_FIDELITYFX_DIR`, else `amd-sdk\FidelityFX\bin` here |
| `-Build diag` | the diagnostics build (slower; captures, timelines, recording time in the F3 panel) |
| `-More @{BRAVICE_X='1'}` | add or override any switch |

The F1 menu settings (`bravice-settings.txt`) are applied at every start. Explicit
launcher/command-line choices for console profile, DLSS mode, frame-generation on/off,
multiplier and backend take precedence over older saved F1 values.
Delete that file to return to the script defaults. Full screen: start the game, then run
`.\scripts\fullscreen.ps1` in another window. Logs go to
`%LOCALAPPDATA%\bravice\logs`, saves to `%LOCALAPPDATA%\bravice\data`.

If the menu works but loading a scene closes the game, see the
[Windows memory troubleshooting guide](docs/windows-memory.md). It shows how
to check memory on systems with 32 GB of RAM or GPUs with 8 GB of VRAM.

## How it works, and the findings

- [docs/README-foxhound.md](docs/README-foxhound.md): foxhound's own README
  (set-up by hand, warming up, its switches).
- [docs/architecture.md](docs/architecture.md): the layer's parts.
- [docs/findings.md](docs/findings.md): measurements behind the choices.
- [docs/dlss.md](docs/dlss.md): DLSS and Frame Generation.
- [docs/linux-proton.md](docs/linux-proton.md): building on Linux and first
  runs under Proton (experimental).
- [docs/fork-ray-tracing.md](docs/fork-ray-tracing.md): the title's ray tracing
  and the light estimate.
- [docs/asset-policy.md](docs/asset-policy.md): what may and may not be in this
  repository.

## Origins, contributions and acknowledgements

BRAVIce_Nvidia_AMD is a Brazilian community project built upon the work, research, fixes and applications contributed by several projects and developers.

The project incorporates or adapts code, corrections, rendering techniques, research and supporting tools from the following repositories:

- [VIctory-NVIDIA](https://github.com/trustno1-coder/VIctory-NVIDIA)
- [Kelvaroq](https://github.com/stellarr-studio/kelvaroq)
- [hyphennn](https://github.com/fxceless/victory-fork)
- [XCL](https://github.com/xcl-dev/xcl)
- [AvatarManz](https://github.com/avatarmanz/VIctory-7900XTX)
- [BELOBUG](https://github.com/Belobug/VIctory-Belobug-AMD)

We acknowledge the developers and contributors behind these projects. Their work helped provide the technical foundation, ideas, fixes and additional resources used throughout this NVIDIA-focused port. Specific attributions are also retained in source files and documentation where applicable.

The published Matport repository was created from a source snapshot and does not preserve the upstream Git commit history. This project does not claim upstream commits or pull requests as its own.

NVIDIA Streamline, DLSS and Reflex are NVIDIA technologies and are obtained separately under their respective terms. Third-party tools and components remain the property of their respective authors.

### Performance reference

A separate test computer used during Matport development reported performance of up to **30 FPS**:

| Component | Test system |
|---|---|
| CPU | AMD Ryzen 5 7500F |
| Memory | 32 GB DDR5 6000 MHz CL30 XPG |
| GPU | Gigabyte GeForce RTX 5070 Gaming OC |
| Observed result | Up to 30 FPS |

This is an observed result under a specific test configuration and game scene, not a guaranteed performance level. Results vary with scenes, settings, drivers and hardware.

**Test logs:** The logs for this 30 FPS test will be published in a subsequent repository update. They are not included in this release.

### Development roadmap

The next planned update is expected to include:

- An additional Mod Menu.
- Further rendering and compatibility fixes.
- More performance optimizations focused on increasing FPS.

These items are planned work, not features available in the current version unless they are implemented and tested.


### Recent upstream performance integration

The GPU safe-copy path now includes the small-copy optimization from
[VIctory-NVIDIA](https://github.com/trustno1-coder/VIctory-NVIDIA), commit
[6511915](https://github.com/trustno1-coder/VIctory-NVIDIA/commit/6511915cb6ac7e317574ee1bc8bfc88832bf1333).
Copies smaller than 1 KiB use fault-guarded SSE2 moves; larger copies retain
`rep movsb`. Set `BRAVICE_SMALL_COPY=0` to disable this path, or set a different
byte threshold. Boundary tests cover copies that cross into an inaccessible
page. This optimization is integrated into the source; CI must pass before it
is considered validated in a packaged runtime.

## License

GPL-3.0-or-later, as VIctory and foxhound. See [LICENSE](LICENSE); the one file
that is not covered is named in [docs/asset-policy.md](docs/asset-policy.md).


## BRA VIce 3 desktop launcher

The Windows launcher in `launcher/` is **BRA VIce 3**. It is a multi-game library with Matport VI built in.

**Layout**
- Icon rail on the left: your games, plus `+` to add one.
- Top bar: Home, Library, Tools and Help tabs, and the language picker (Português / English).
- Home:
  - the game you picked, with a Series X / Series S switch;
  - a "Ready to play" card with **PLAY** and three steps (Prepare, Shaders, Play);
  - an art card with tips;
  - status for the graphics card, the runtime and the shaders.

**One click to play.** PLAY runs `scripts/play-foxhound.ps1`, which does all the preparation before the game opens:
- it downloads and checks the runtime;
- with DLSS on, it checks NVIDIA's DLSS files;
- the first time, it prepares the shaders. It repeats that only after a change of runtime build, game, graphics driver or shader-affecting switches (`-NoAutoPreload` or `BRAVICE_AUTO_PRELOAD=0` skips it).

**Graphics card**
- The launcher and the script read which card the PC has. With any NVIDIA card present, nothing changes.
- On AMD or Intel, DLSS and this layer's frame generation stay off and the game uses its own upscaler.
- `BRAVICE_GPU_VENDOR=nvidia|amd|intel` forces a choice.

**Per-game settings:** console profile, DLSS mode, frame generation (type and multiplier), cover image, and the **F11 mod menu** switch (off by default).

**Library:** stored in `%LOCALAPPDATA%\MatportVI\library.json`. Other Windows games launch directly with their saved arguments and working folder.

**Status and file selection:** the "Playing" indicator follows the actual game window belonging to this runtime, not background warm/preload helper processes. Selecting the Matport folder or the game's executable saves the path and refreshes the launcher in place; it does not close the launcher.

**Build:** the `Build BRA VIce Launcher` workflow publishes a self-contained `BRA VIce.exe` (no .NET install needed). On the `teste` branch it also goes to the `test-build` pre-release.

```powershell
dotnet publish launcher/MatportLauncher.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
```

On first use, open **Tools → Matport folder** and select the folder that contains `scripts/play-foxhound.ps1`. The launcher contains no game files and no NVIDIA or AMD DLLs.
