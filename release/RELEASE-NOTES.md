# BRAVIce - Caminos v1.0

**Uma edição comunitária do port para Windows, com runtime x64, lançador gráfico BRA VIce, perfil inicial configurado e um conjunto de melhorias de compatibilidade, renderização, streaming, memória e desempenho.**

O BRAVIce é um fork comunitário da família VIctory. A edição Caminos reúne a base técnica incorporada ao projeto, correções e otimizações desenvolvidas neste fork e contribuições/adaptações de outros repositórios da comunidade. **Os projetos que forneceram código, correções ou referências técnicas estão destacados na seção “Projetos e origens das melhorias”.**

> Esta release distribui o port e suas ferramentas, não o jogo. O usuário precisa fornecer sua própria cópia legal dos arquivos do título. Nenhum executável, dump, mapa, textura ou outro asset proprietário do jogo é incluído.

## O que está incluído na Caminos v1.0

- **Runtime Windows x64:** `bravice.exe`, compilado em Release a partir do código desta edição.
- **BRA VIce:** lançador gráfico independente, publicado como `BRA.VIce.exe`. Permite selecionar a pasta do port e o executável do jogo, configurar opções e iniciar a execução sem compilar manualmente.
- **Pacote completo:** `BRAVIce-Caminos-v1.0.zip`, com runtime, scripts, configurações, documentação e instruções de instalação.
- **Verificações SHA-256:** arquivos de hash acompanham os binários e o pacote para conferência de integridade.
- **Direct3D 12:** backend gráfico do port para Windows, com caminhos de compatibilidade para GPUs NVIDIA, AMD e Intel, conforme os recursos anunciados pelo dispositivo.
- **NVIDIA:** integração com Streamline, DLSS Super Resolution e DLSS Frame Generation nas GPUs e drivers compatíveis.
- **AMD/Intel:** integração com AMD FidelityFX/FSR nos dispositivos que anunciam suporte, sem tentar carregar o caminho NVIDIA quando ele não é aplicável.
- **Menu F1:** configurações gráficas e de desempenho salvas em `bravice-settings.txt` e aplicadas na próxima inicialização, salvo opções identificadas como alteração em tempo real.
- **Painel F3:** informações de desempenho e diagnóstico, incluindo FPS, frametime, draws, atividade da GPU e da thread de submissão, cópias, RAM e VRAM.
- **Menu F11:** menu de mods/trainer, quando habilitado no lançador. Faça backup dos saves antes de usar.

### Perfil inicial Caminos

O pacote inicia com estas configurações em `bravice-settings.txt`:

```ini
# Saved by the F1 menu; applied over the play settings at every start (an empty value: unset).
BRAVICE_AMBIENT_SPECULAR=0
BRAVICE_MENU_RES=1080to1440
BRAVICE_MENU_FPS=1000
BRAVICE_MENU_CONSOLE=series-s
BRAVICE_MENU_DLSS=performance
BRAVICE_MENU_FRAMEGEN=0
```

Esse perfil usa o caminho Series S, saída 1080-to-1440, DLSS Performance e geração de quadros desligada como ponto de partida. O menu F1 permite ajustar as opções compatíveis com a GPU e o runtime.

## Motores e melhorias técnicas

Os subsistemas trabalham em conjunto. Cada motor atua sobre um gargalo ou uma classe de problema diferente. A presença de um recurso no código não significa necessariamente que esteja ligado por padrão ou que tenha validação visual completa em todas as GPUs.

### 1. Streaming e integridade de texturas

- A fila de uploads acompanha os slots e só permite que uma textura seja usada depois que a cópia para a GPU terminou.
- A rechecagem persistente cobre texturas bindless que mudam depois do primeiro envio.
- O acompanhamento de aliases identifica páginas de memória que podem ser alteradas pelo jogo por outro endereço, evitando que o BRAVIce mantenha uma cópia antiga.
- O fingerprint compara uma pequena amostra da memória e agenda novo upload quando encontra diferença, em vez de reenviar tudo a cada quadro.
- O fluxo de read-back devolve à memória do jogo resultados de texturas escritos pela GPU que também precisam ser consultados pela CPU.
- A opção de uploads antecipados (`BRAVICE_UPLOAD_AHEAD`) pode preparar texturas em uma fila de cópia separada. É opcional e vem desligada por padrão.
- **BRAV LOD Streaming:** mantém níveis menores como fallback quando a VRAM fica pressionada. O caminho continua em desenvolvimento e requer mais validação em jogo.

### 2. Tradução e correção de shaders

- Traduz os contêineres de shaders do Xbox para shaders aceitos pelo Direct3D 12 do PC.
- Aplica caminhos específicos para wave/quad, derivadas, sombras, água e leitura de recursos.
- Inclui correções para gravação de palavras empacotadas, conversões float-para-inteiro e execução de lanes auxiliares em shaders de pixel.
- Algumas transformações são protegidas por digest do contêiner e fingerprint do bytecode para limitar a aplicação ao shader esperado.
- O comportamento visual de determinadas correções ainda precisa de validação em diferentes cenas e GPUs. O README identifica opções de diagnóstico e reversão.

### 3. Cache e aquecimento de pipelines

- O preload traduz shaders e prepara pipelines antes da sessão.
- O modo warm reaproveita o histórico de pipelines usados.
- A verificação por pipeline considera a saída traduzida e o estado gráfico efetivo, além do driver, adaptador e executável.
- Quando a entrada efetiva não mudou, evita recriar pipelines desnecessariamente.
- A primeira execução após mudança relevante pode levar mais tempo; execuções seguintes podem reaproveitar o cache do driver e do BRAVIce.

### 4. Submissão, relay e paralelismo

- Separa a preparação das listas de comandos do envio à GPU, permitindo sobrepor trabalho de CPU e submissão.
- Distribui tarefas de cópia, atualização de descritores e verificações de memória entre trabalhadores.
- Usa blocos menores, índices e operações vetoriais nos caminhos em que são aplicáveis.
- Inclui otimizações de relay e de cópia para reduzir trabalho repetido na thread de submissão.
- Os resultados variam conforme a cena e o hardware; não representam promessa de FPS fixo.

### 5. Memória de GPU e orçamento de VRAM

- Acompanha o orçamento de memória informado pelo DXGI.
- Gerencia filas e pools de upload e evita expor slots antes da conclusão das cópias.
- Procura preservar espaço para DLSS e Frame Generation quando esses recursos estão ativos.
- Inclui caminhos de controle de buffers e admissão de uploads sob pressão de memória.
- Em GPUs de 8 GB, a pressão de VRAM ainda pode limitar texturas e estabilidade. O perfil Series S e Frame Generation desligada são escolhas conservadoras para começar.

### 6. Cache de arquivos e streaming em SSD

- O cache opcional pode armazenar dados de streaming já descompactados em `%LOCALAPPDATA%\\bravice\\ssd-cache`.
- Nas sessões seguintes, os dados podem ser lidos do SSD sem repetir parte do trabalho de descompressão da CPU.
- O cache fica fora da pasta do repositório e dos arquivos do jogo.
- O tamanho é configurável; consulte o README para os controles disponíveis.

### 7. Renderização e compatibilidade gráfica

- Correções para draws descartados, plano de interface, dados de faces, vídeo de introdução e problemas de renderização descritos no README.
- Caminhos específicos para wave32 e wave64, respeitando diferenças entre GPUs.
- Estimativa de iluminação indireta e reflexos nos caminhos em que o ray tracing original não está disponível ou não é viável.
- Correções e opções de diagnóstico para iluminação volumétrica da água e superfícies translúcidas.
- DLSS e Frame Generation NVIDIA, e FidelityFX/FSR em hardware compatível.

## Projetos e origens das melhorias

O BRAVIce não surgiu isoladamente. Ele reúne uma cadeia de trabalho comunitário. A lista abaixo destaca os repositórios que forneceram base, código, correções ou referências técnicas. **Crédito de origem não significa que todo o conteúdo daquele projeto esteja presente integralmente nesta release.** Quando a contribuição foi usada como referência ou comparada, isso é indicado explicitamente.

### Projetos-base e contribuições incorporadas

<details>
<summary><strong>Marvisak/VIctory</strong> | Projeto original da camada de compatibilidade</summary>

https://github.com/Marvisak/VIctory

É a origem da camada de compatibilidade que executa a build Xbox no Windows a partir dos arquivos fornecidos pelo próprio usuário. Fornece a arquitetura e os serviços fundamentais, incluindo loader, serviços de runtime, backend Direct3D 12 e recompiler de shaders.

O BRAVIce é parte dessa linhagem comunitária. O repositório atual contém um snapshot de código e não importou o histórico Git upstream completo.
</details>

<details>
<summary><strong>readmet3xt-lab/foxhound</strong> | Base técnica NVIDIA incorporada ao projeto</summary>

https://github.com/readmet3xt-lab/foxhound

Base técnica incorporada ao projeto a partir de 26/11/2026. Entre os elementos dessa linha estão o perfil Series X em 2560x1440, integração de DLSS Super Resolution e DLSS Frame Generation via NVIDIA Streamline, estimativa de iluminação indireta e reflexos e redução de travamentos em transições de cena.

Documentação técnica de arquitetura e medições: `docs/README-foxhound.md` e `docs/findings.md`.
</details>

<details>
<summary><strong>avatarmanz/VIctory-7900XTX</strong> | Submissão, write guards e relay</summary>

https://github.com/avatarmanz/VIctory-7900XTX

Uma das linhas importantes da evolução de desempenho que antecedem esta edição. O README do projeto identifica essa origem para a linha de submissão, proteções de escrita (write guards), relay e boa parte do trabalho de velocidade que serviu de ponto de partida para essa parte do fork.
</details>

<details>
<summary><strong>codec-d/cool_fox</strong> | Base do fork intermediário</summary>

https://github.com/codec-d/cool_fox

Identificado no histórico de desenvolvimento como a base a partir da qual uma das linhas do fork foi iniciada.
</details>

<details>
<summary><strong>fxceless/victory-fork</strong> | Correções de interface, dados de faces e read-back</summary>

https://github.com/fxceless/victory-fork

Forneceu uma base importante e contribuições que incluem texture read-back, buffers pequenos na memória da GPU e hashes calculados sobre os próprios bytes dos buffers. O README também identifica os PRs 1189 e 927 como origem das correções do plano de interface no perfil Series S e do transporte de dados de faces.
</details>

<details>
<summary><strong>DexNom/VIctory</strong> | Resolução nativa, FidelityFX e correções de renderização</summary>

https://github.com/DexNom/VIctory

Crédito de origem para saída nativa 1440p, caminho FidelityFX no perfil Series X e correções de ray tracing. As notas técnicas também identificam contribuições relacionadas à contagem de threads de ray dispatch, cube gradients e junção de sparse ranges.
</details>

<details>
<summary><strong>Belobug/VIctory-Belobug-AMD</strong> | Renderizador, iluminação e upload de texturas</summary>

https://github.com/Belobug/VIctory-Belobug-AMD

Contribuições identificadas incluem a estimativa de iluminação, ports do renderer, uso do constants heap in-place, registros de heap, ordem de upload de texturas e controle de intervalo de frames. As notas de desenvolvimento também apontam pipeline workers para screen passes e organização de pipeline/constant buffers.
</details>

<details>
<summary><strong>FQY55kai/ZJOU-VICTORY</strong> | Otimizações de render targets</summary>

https://github.com/FQY55kai/ZJOU-VICTORY

Referência comunitária identificada nas notas técnicas para evitar configurar render targets novamente quando não houve mudança. Algumas correções de shader dessa linha foram estudadas, sem afirmar que todas foram incorporadas.
</details>

<details>
<summary><strong>myokex/victory-amd</strong> | Linha comunitária AMD</summary>

https://github.com/myokex/victory-amd

Parte da linhagem AMD citada nos créditos do projeto, em conjunto com contribuições de Spexivus, joroyt e tightfall. O README também identifica a linha victory-amd/eikkapine como origem de caminhos aproveitados para streaming de texturas, cache de arquivos, pools de buffers, prioridade de tarefas e compatibilidade.
</details>

### Repositórios usados como referência ou para melhorias específicas

<details>
<summary><strong>ProjectLeonida/mandy</strong> | Rechecagem de texturas bindless e aliases de memória</summary>

https://github.com/ProjectLeonida/mandy

Referência/adaptação para a rechecagem periódica de texturas bindless alteradas depois do primeiro upload e para acompanhar páginas de memória que podem ser modificadas por endereços alternativos (aliases). O objetivo é detectar conteúdo de textura desatualizado e solicitar novo upload apenas quando necessário.
</details>

<details>
<summary><strong>Dipuuu111/VIctory-NVIDIA-Lite</strong> | Comparação do fluxo de slots bindless</summary>

https://github.com/Dipuuu111/VIctory-NVIDIA-Lite

Usado como referência de comparação para o fluxo de slots bindless relacionado à estratégia de rechecagem de texturas.
</details>

<details>
<summary><strong>trustno1-coder/VIctory-NVIDIA</strong> | Evicção/limpeza de VRAM</summary>

https://github.com/trustno1-coder/VIctory-NVIDIA

A issue/PR #3829 é a origem identificada para a proposta de limpeza/evicção de VRAM associada à fila de texturas. No BRAVIce, esse caminho permanece desligado por padrão porque pode liberar texturas cedo demais. É uma opção experimental, não uma otimização recomendada para todos os usuários.

O README também atribui a VIctory-NVIDIA a validação de slot antes da liberação e duas correções de tradução de shader: palavra empacotada gravada nos quatro canais e conversão float-para-inteiro sem arredondamento duplicado.
</details>

<details>
<summary><strong>ivall/xcl</strong> | Pesquisa comparativa, sem código incorporado</summary>

https://github.com/ivall/xcl

Foi consultado para entender o comportamento do mesmo título sob outra camada de compatibilidade. O README declara expressamente que código desse projeto não está incluído no BRAVIce.
</details>

### Trabalho próprio do fork BRAVIce

As seguintes integrações, ferramentas e alterações são mantidas como trabalho deste fork, sem atribuí-las integralmente a um repositório externo:

- Menu F1, persistência das configurações em `bravice-settings.txt`, painel F3 e integração do lançador BRA VIce.
- Empacotamento da edição Caminos, perfil inicial, scripts de execução e tutorial de instalação.
- Integração e seleção dos caminhos NVIDIA/AMD/Intel e preparação sob demanda de componentes oficiais dos fornecedores, com verificações de assinatura quando aplicável.
- Integração dos controles de geração de quadros e gerenciamento de memória para os caminhos suportados.
- Correções específicas do jogo no caminho de shaders e água, controles de diagnóstico e proteções por fingerprint/digest descritas no README.
- Ajustes de tradução de shaders, execução de lanes auxiliares e caminhos específicos de renderização que o README identifica como alterações deste fork.
- Integração dos motores de streaming, cache, aquecimento de pipelines, relay e paralelismo na configuração distribuída nesta edição.

### Componentes e ferramentas oficiais de terceiros

- **NVIDIA Streamline, DLSS e Reflex:** tecnologias e bibliotecas da NVIDIA. São obtidas/carregadas conforme necessário; bibliotecas proprietárias não são distribuídas como código-fonte do BRAVIce.
- **AMD FidelityFX/FSR:** componentes oficiais AMD, obtidos sob demanda conforme o caminho suportado pelo dispositivo.
- **Microsoft Direct3D 12 Agility SDK:** componente oficial Microsoft, usado quando necessário para recursos D3D12 e Shader Model 6.6.
- **Rust, .NET e GitHub Actions:** ferramentas de compilação, publicação do lançador e automação de release.
- O desenvolvimento também utilizou ferramentas assistidas por IA, incluindo Claude Code, conforme indicado nos créditos do projeto. Isso não substitui a autoria e validação das alterações do repositório.

## Instalação e primeiro uso

1. Baixe `BRA.VIce.exe` e `BRAVIce-Caminos-v1.0.zip` nos arquivos desta release.
2. Extraia o ZIP em uma pasta nova.
3. Abra o lançador e selecione a pasta extraída que contém `scripts\\play-foxhound.ps1`.
4. Selecione o `game_scarlett_master.exe` da sua própria instalação.
5. Confira o perfil inicial e clique em **JOGAR**.
6. Aguarde a preparação inicial de shaders e pipelines. A primeira execução após uma atualização pode demorar mais.
7. Use F1 para opções, F3 para diagnóstico e F11 para o menu de mods quando habilitado.

O pacote inclui o tutorial completo `LEIA-ME-PRIMEIRO.md`. A versão no repositório está em [release/CAMINOS.md](https://github.com/0moonknight/BRAVIce_Nvidia_AMD/blob/main/release/CAMINOS.md).

## Configurações recomendadas e problemas conhecidos

- Em GPUs com **8 GB de VRAM** ou PCs com **16 GB de RAM**, comece pelo perfil Series S e mantenha Frame Generation desligada.
- A geração de quadros e os upscalers podem consumir memória adicional.
- BRAV LOD Streaming e uploads antecipados são caminhos em desenvolvimento/experimentais; não são garantias de ganho ou de correção visual.
- Texturas distantes podem demorar a aparecer sob pressão de VRAM. Flicker, reflexos, materiais específicos e artefatos podem variar conforme driver, cena e configuração.
- Se houver tela preta, travamento ou artefatos, teste primeiro sem Frame Generation e sem opções experimentais. Altere uma opção por vez.
- Faça backup dos saves antes de usar o menu F11 ou trocar de versão.
- Para relatar falhas, anexe os logs da execução e informe GPU, RAM, Windows, versão do port e perfil usado. Revise os caminhos pessoais presentes nos logs antes de publicá-los.

Os logs normalmente ficam em `%LOCALAPPDATA%\\bravice\\logs` e em `%LOCALAPPDATA%\\BRAVIce\\data\\7952987A\\`, conforme o tipo de falha. O README contém os nomes dos arquivos e orientações para coleta.

## Testes, medições e transparência

O README do repositório documenta os equipamentos de teste, medições e limitações por configuração. Resultados obtidos em computadores diferentes não devem ser atribuídos à máquina principal de desenvolvimento. O desempenho depende de GPU, driver, CPU, RAM, VRAM, resolução, perfil e cena.

**Não há promessa de FPS fixo, ausência total de artefatos ou funcionamento idêntico em todas as GPUs.** “Implementado no código”, “ativado por padrão” e “validado visualmente em jogo” são estados diferentes. Consulte o README e os documentos técnicos em `docs/` para detalhes e ressalvas.

## Código-fonte, créditos e licença

- **Repositório BRAVIce:** https://github.com/0moonknight/BRAVIce_Nvidia_AMD
- **Licença:** GPL-3.0-or-later. Consulte o arquivo `LICENSE` e `docs/asset-policy.md` para as condições e a política de assets.
- **Documentação:** README e diretório `docs/` do repositório.

BRAVIce é um projeto comunitário independente. Não é afiliado, patrocinado ou endossado pela Rockstar Games, Microsoft, NVIDIA ou AMD. Os nomes e marcas citados pertencem aos seus respectivos titulares.
