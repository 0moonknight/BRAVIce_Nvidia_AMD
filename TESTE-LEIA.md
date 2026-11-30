# Branch `teste`: o que mudou e como testar

Versão de teste do Matport VI / BRA VIce, de 30/11/2026.

Esta branch publica a sua própria pré-release, **`test-build`**: `victory.exe` e `BRA VIce.exe`. A `latest-build`, que os jogadores usam, continua intacta.

## Como testar

1. Baixe o código desta branch: **Code → Download ZIP**, com a branch `teste` selecionada.
2. Baixe o `BRA.VIce.exe` da pré-release `test-build`.
3. Abra o BRA VIce. Na primeira vez, vá em **Ferramentas → Pasta do Matport** e escolha a pasta do ZIP.
4. Clique em **Adicionar jogo** e escolha o `game_scarlett_master.exe`. O lançador reconhece o jogo e escolhe as opções recomendadas para a sua placa.
5. Clique em **JOGAR**.

Ao clicar em JOGAR, o script faz toda a preparação antes de abrir o jogo:

- **Runtime:** baixa o runtime da `test-build` e confere o SHA-256.
- **NVIDIA:** baixa os arquivos do DLSS e confere a assinatura deles.
- **Shaders:**
  - Na primeira vez, prepara os shaders antes de abrir o jogo. Pode demorar bastante.
  - Depois disso, a preparação só se repete se mudar a versão do runtime, o jogo, o driver da placa de vídeo ou as opções que afetam os shaders.
  - Para pular a preparação, use `-NoAutoPreload` ou `VICTORY_AUTO_PRELOAD=0`.
- **Reaproveitamento no aquecimento:** o `warm-done.txt` passa a guardar uma identidade por pipeline, calculada com a tradução completa de cada shader (DXIL e metadados usados na root signature/recursos), os estágios e o estado gráfico. A identidade também inclui driver, adaptador e executável. Quando o tradutor muda, o programa consulta/traduz os shaders pelo cache e compara as saídas individualmente; só pipelines cuja entrada efetiva mudou ou ainda não foi aquecida são criados pelo driver. Registros antigos com fingerprint global não são aceitos como prova de conclusão, então a primeira execução após esta atualização fará a comparação e poderá aquecer o que ainda não tiver identidade individual.
- **Pré-verificação do Direct3D 12 no aquecimento:** `warm` e `preload` podem ser chamados diretamente pelo launcher, sem passar por `victory play`. Agora eles verificam o Shader Model 6.6 antes de criar qualquer pipeline no dispositivo host. Se necessário, o runtime baixa e valida a assinatura/hash do Agility SDK oficial da Microsoft antes de iniciar os workers. A decisão usa as capacidades do Direct3D 12 e vale para AMD, NVIDIA e Intel, sem tratamento especial baseado apenas no nome da placa.

Antes de usar o mod menu, faça um backup dos saves. Eles ficam em `%LOCALAPPDATA%\victory\data\7952987A\saves`.

## O que mudou

### Desempenho

| Mudança | De onde veio | Efeito esperado |
|---|---|---|
| Índice dos escritores no planejamento das etapas da placa (`VICTORY_HOLDER_INDEX`, ligado; `=0` desliga) | Árvore Belobug, 29/11 | O planejamento custava cerca de 11 ms por frame. Nos testes do Belobug, a busca caiu de 25,8 para 2,7 ms com 14.000 escritores, com o mesmo resultado. Um teste aqui confere que o índice acha exatamente os mesmos escritores |
| Memória de envio arredondada em passos de 64 MB acima de 256 MB, em vez da próxima potência de 2 | Logs da RX 6900 XT | Um envio de 1,1 GB pedia 2 GiB. Agora pede o que precisa |

### AMD (testado com logs de RX 6900 XT, Xeon E5-2666 v3 e 16 GB)

- **Detecção da placa:** o script e o lançador detectam a placa de vídeo. Se o PC tiver qualquer placa NVIDIA, o comportamento fica exatamente como antes.
- **DLSS e geração de quadros:** numa AMD ficam desligados. O DLSS não roda em AMD, e a geração FSR 3 desta camada depende do DLSS. O jogo usa o upscaler dele.
- **Falta de memória:** o erro "sem memória" (0x8007000E), que derrubava o jogo em Series X com 16 GB de RAM, vinha de um único pedido de 2 GiB. Está corrigido pelo arredondamento acima.
- **Perfil:** com 16 GB de RAM, o script recomenda Series S, que foi o mais estável (mediana de 9,3 fps).

### Imagem

- **Iluminação volumétrica da água em GPUs wave32:** a correção combina a forma pareada exata dos dois shaders de luz, a preservação do desvio em torno do loop de fatias, a tradução wave-wide de `CS_TransmissionVolumetrics_VolumePortalsOnly` e a alocação de um slot por lane em `CS_TransmissionVolumetrics_GenerateTiles`. A reescrita de `GenerateTiles` só roda quando o digest do contêiner do jogo e o fingerprint do bytecode correspondem exatamente à versão conhecida. `VICTORY_WATER_TILE_SLOTS=0` desativa apenas essa reescrita; `VICTORY_WAVE_LOOP_SKIPS=0` desativa a tentativa com o desvio preservado. Os testes automatizados cobrem o mecanismo de reescrita e a preservação do código fora dos dois appends. A confirmação visual final ainda depende de executar a cena no jogo com `WATER LIGHT` ligado. Desligar `WATER LIGHT` é apenas diagnóstico, pois remove a iluminação volumétrica e escurece a água.

- **Helper lanes em shaders de pixel (sombras/derivadas):** a tradução preserva o valor de cada helper lane quando o shader usa leitura da primeira lane (`v_readfirstlane`). Isso evita que lanes auxiliares fiquem sem amostra em loops de waterfall e prejudiquem derivadas nas bordas dos triângulos. A correção fica ligada por padrão (`VICTORY_HELPER_OWN=0` desativa apenas para diagnóstico). A opção também faz parte da chave do cache de shaders. Os testes de tradução incluem `quad_neighbours_at_a_triangles_edge_are_read` e `a_pixel_first_lane_loop_serves_helper_lanes`. A validação visual dentro do jogo ainda está pendente.

- **Luz atrás de superfícies translúcidas (ScarlettPort #222):** sem raytracing, essa luz atravessava paredes e dava um brilho violeta dentro de casa. Agora ela é limpa logo depois do programa de luz do jogo. `VICTORY_TRANSLUCENT_BACKLIGHT=1` volta ao comportamento do jogo.

### Menus no jogo

- **F1:** visual novo. A caixa preta deu lugar a blocos escuros só atrás do texto, e o jogo aparece entre eles. A linha escolhida tem uma barra rosa e o título fica destacado.
- **F11, mod menu:** só funciona com "Mod menu F11" ligado no lançador. Ele chama as funções do próprio jogo, conferidas byte a byte. Itens:
  - curar e modo deus;
  - tirar procurado, procurado +1 e −1;
  - **nunca procurado** e **procurado máximo** (novos);
  - consertar veículo e **auto-conserto do veículo** (novo);
  - próximo clima e hora do dia;
  - veículos de cheat;
  - dinheiro.

  Funções de trainer como teletransporte, munição infinita, super pulo e noclip precisam de engenharia reversa de cada função do jogo. Por isso ainda não estão aqui.

### Lançador BRA VIce 3

- **Status Jogando:** agora considera a janela principal do processo `victory.exe` do runtime selecionado. Processos auxiliares de aquecimento/pré-carregamento sem janela não deixam o status preso em "Jogando".
- **Seleção de caminhos:** escolher a pasta do port ou o `game_scarlett_master.exe` salva a seleção e atualiza a tela atual. O launcher permanece aberto; erros ao salvar/atualizar opções ou recarregar imagens são tratados sem encerrar o aplicativo.
- **Layout:** barra lateral, banner do jogo escolhido, grade de capas com busca e botão JOGAR em degradê.
- **Idioma:** botões **PT / EN** na tela inicial e seletor de idioma na barra lateral.
- **Placa de vídeo:** mostra a placa detectada. Numa AMD, as opções que não funcionam nela ficam desligadas.
- **Mod menu:** interruptor do mod menu F11 em cada jogo.
- **Aba Ferramentas:** DLSS, FSR, pasta do Matport, logs e saves.

O `tools/launcher/MatportLauncher.cs` (o lançador clássico) teve os acentos corrigidos: o arquivo estava com a codificação duplicada.

## O que não deu para trazer

- **ScarlettPort:** fora a luz translúcida, o resto é renomeação ou suporte a falhas de placas AMD no caminho dele.
- **DexNom (AMD):** é outra base, a VIctory original de 25/11, com cerca de 1 fps. O FSR 4 de upscaling dela não se encaixa na nossa base sem reescrever a etapa de apresentação.
- **Belobug 28/11:** a maior parte das mudanças é da arquitetura dele (fila de envio, janelas de memória). Só o índice dos escritores encaixou no nosso código.
