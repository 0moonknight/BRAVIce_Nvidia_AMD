# BRAVIce - Caminos v1.0

A edição **Caminos v1.0** reúne o port comunitário BRAVIce para Windows, o runtime compilado para Windows x64, o lançador gráfico independente BRA VIce e um pacote pronto para configurar. Esta é uma distribuição do código da branch `main`, não uma distribuição do jogo.

## O que vem nesta versão

- **Runtime Windows x64 (`bravice.exe`)** compilado a partir do código-fonte desta edição.
- **BRA VIce**, lançador gráfico independente, para selecionar a pasta do port e o executável do jogo, configurar o perfil e iniciar o jogo sem compilar manualmente.
- **Compatibilidade gráfica NVIDIA e AMD/Intel:** Direct3D 12 como backend; DLSS/Streamline nas GPUs NVIDIA compatíveis e FidelityFX/FSR nos dispositivos que anunciam suporte.
- **Perfil inicial Caminos** em `bravice-settings.txt`:
  - `BRAVICE_AMBIENT_SPECULAR=0`
  - `BRAVICE_MENU_RES=1080to1440`
  - `BRAVICE_MENU_FPS=1000`
  - `BRAVICE_MENU_CONSOLE=series-s`
  - `BRAVICE_MENU_DLSS=performance`
  - `BRAVICE_MENU_FRAMEGEN=0`
- **Motores de streaming e integridade de texturas:** controle de slots e uploads, rechecagem tardia de texturas bindless e acompanhamento de aliases de memória.
- **Read-back e uploads de textura:** retorno à memória do jogo de dados escritos pela GPU e uma fila opcional de uploads antecipados, desligada por padrão.
- **BRAV LOD Streaming:** níveis menores como fallback sob pressão de VRAM. Este caminho continua em desenvolvimento e requer validação adicional em jogo.
- **Tradução de shaders Xbox → Direct3D 12:** correções específicas de wave/quad, água, sombras, derivadas e leitura de recursos.
- **Cache e aquecimento de pipelines:** reaproveitamento de traduções e preparação de pipelines para reduzir trabalho repetido nas inicializações seguintes.
- **Submissão, relay e paralelismo:** separação da preparação e envio de comandos, com trabalho distribuído entre threads.
- **Gerenciamento de memória da GPU:** acompanhamento do orçamento DXGI, pools de upload e buffers, com atenção ao espaço necessário para upscalers e geração de quadros.
- **Cache opcional de streaming em SSD:** guarda dados já descompactados fora da pasta do port para reduzir trabalho repetido de CPU em sessões posteriores.
- **Ferramentas durante o jogo:** menu F1, painel F3 e menu F11 quando habilitado no lançador.

## De onde vieram as melhorias

O BRAVIce é um fork comunitário que combina uma base técnica preexistente com integrações, correções e otimizações próprias. As origens abaixo distinguem código e ideias adaptados de terceiros, componentes oficiais e trabalho desenvolvido neste fork.

### Base do port e arquitetura

- **VIctory:** ponto de partida do port e da infraestrutura que permite executar a build Xbox no Windows. O repositório atual contém um snapshot do código; o histórico Git upstream não foi importado. Portanto, não reivindicamos commits ou PRs upstream como commits deste repositório.
- **foxhound** ([readmet3xt-lab/foxhound](https://github.com/readmet3xt-lab/foxhound)): base técnica incorporada ao projeto desde 26/11/2026. Entre os elementos dessa linha estão o perfil Series X, integração de DLSS Super Resolution e Frame Generation via NVIDIA Streamline, estimativa de iluminação indireta/reflexos e redução de travamentos em transições de cena.
- **victory-amd** ([eikkapine/victory-amd](https://github.com/eikkapine/victory-amd)): referências, código e técnicas aproveitados em caminhos de streaming de texturas, cache de arquivos, pools de buffers, prioridade/execução de tarefas e correções de compatibilidade. As notas técnicas do README identificam os casos atribuídos a esse projeto.
- **fxceless:** contribuições identificadas no README como origem das correções para plano de interface no perfil Series S e transporte de dados de faces, relacionadas aos PRs 1189 e 927.
- **CGBJ renderer:** origem indicada para o caminho de construção da estrutura de ray tracing no backend NVIDIA.

### Correções de textura e shader adaptadas

- **trustno1-coder/VIctory-NVIDIA, issue/PR #3829:** origem da proposta de limpeza/evicção de VRAM associada à fila de texturas. No BRAVIce ela permanece desligada por padrão porque pode liberar texturas cedo demais; é uma opção experimental.
- **VIctory-NVIDIA:** origem das correções de validação de slot antes da liberação e de duas correções de tradução de shader: gravação de palavra empacotada nos quatro canais e conversão float-para-inteiro sem arredondamento duplicado.
- **ProjectLeonida/mandy** ([repositório](https://github.com/ProjectLeonida/mandy)): referência/adaptação para rechecagem periódica de texturas bindless e acompanhamento de páginas de memória acessadas por endereços alternativos (aliases).
- **VIctory-NVIDIA-Lite** ([repositório](https://github.com/Dipuuu111/VIctory-NVIDIA-Lite)): referência de comparação para o fluxo de slots bindless usado na estratégia de rechecagem.

### Trabalho desenvolvido neste fork BRAVIce

As seguintes integrações e alterações estão identificadas no README como trabalho deste fork, não como recursos atribuídos integralmente a um projeto externo:

- Menu de configurações F1 e persistência em `bravice-settings.txt`; painel de diagnóstico F3; integração do lançador e inicialização em um clique.
- Integração e seleção dos caminhos NVIDIA/AMD, incluindo a preparação sob demanda de componentes oficiais dos fornecedores, com verificação de assinatura quando aplicável.
- Controle de geração de quadros e gerenciamento de memória para os caminhos suportados.
- Correções específicas do jogo no caminho de shaders e água, controles de diagnóstico e proteções por fingerprint/digest quando descritas no README.
- Otimizações e correções do runtime, scripts, empacotamento, tutorial e automação de publicação que compõem esta edição Caminos.

### Componentes oficiais de terceiros

- **NVIDIA Streamline/DLSS:** bibliotecas e tecnologias da NVIDIA, obtidas conforme necessário. Não são redistribuídas como código proprietário do BRAVIce.
- **AMD FidelityFX/FSR:** componentes oficiais AMD obtidos sob demanda e verificados conforme descrito no README.
- **Microsoft Direct3D 12 Agility SDK:** componente oficial da Microsoft, usado quando necessário para os recursos D3D12/Shader Model 6.6.
- **Rust, .NET e GitHub Actions:** ferramentas de compilação e automação usadas para produzir os binários desta release.

## Instalação e uso

1. Baixe `BRA.VIce.exe` e `BRAVIce-Caminos-v1.0.zip).
2. Extraia o ZIP em uma pasta nova.
3. Abra o lançador e selecione a pasta extraída que contém `scripts\play-foxhound.ps1).
4. Selecione o `game_scarlett_master.exe` da sua própria instalação.
5. Clique em **JOGAR** e aguarde a primeira preparação de shaders e pipelines.

O guia completo está incluído no pacote como `LEIA-ME-PRIMEIRO.md` e também no repositório em [release/CAMINOS.md](https://github.com/0moonknight/BRAVIce_Nvidia_AMD/blob/main/release/CAMINOS.md).

## Limitações e transparência

- O jogo, executáveis do jogo, mapas, texturas e demais dados proprietários **não** são incluídos. É necessária uma cópia própria do usuário.
- Recursos experimentais, como uploads antecipados e BRAV LOD Streaming, não são garantias de desempenho ou correção visual.
- Implementado no código, ativado por padrão e validado visualmente em jogo são estados diferentes. Consulte o README para limitações, opções de diagnóstico, medições e hardware testado.
- O desempenho varia conforme GPU, driver, CPU, RAM, VRAM, resolução e cena. Não há promessa de FPS fixo nem de ausência de artefatos em todas as configurações.
- Faça backup dos saves antes de trocar de versão e revise os logs antes de compartilhá-los, pois podem conter caminhos locais.

## Código, créditos e licença

Código-fonte: [BRAVIce_Nvidia_AMD](https://github.com/0moonknight/BRAVIce_Nvidia_AMD). Licença: GPL-3.0-or-later. Consulte o README e os documentos em `docs/` para detalhes técnicos, créditos e condições de redistribuição.

BRAVIce é um projeto comunitário independente. Não é afiliado à Rockstar Games, Microsoft, NVIDIA ou AMD.
