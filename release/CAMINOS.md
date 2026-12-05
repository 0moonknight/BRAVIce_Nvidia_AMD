# BRAVIce - Caminos v1.0

Primeira edição Caminos do BRAVIce, montada a partir da branch `main`. O pacote inclui o runtime Windows, o lançador BRA VIce e este guia.

## Arquivos para baixar

| Arquivo | Para que serve |
|---|---|
| `BRA.VIce.exe` | Lançador gráfico independente. É o arquivo que a maioria das pessoas deve abrir. |
| `BRAVIce-Caminos-v1.0.zip` | Pasta completa do port, com scripts, runtime e configurações desta versão. |
| `bravice.exe` | Runtime isolado, para quem já mantém a pasta do port configurada. |
| Arquivos `.sha256` | Conferência de integridade dos downloads. |

Não é necessário compilar o projeto para jogar. Os arquivos do jogo não são incluídos.

## 1. Antes de instalar

- Windows 10 ou 11 de 64 bits.
- SSD com espaço livre para o port, caches e preparação de shaders.
- 32 GB de RAM recomendados. Em computadores com 16 GB, comece pelo perfil Series S.
- GPU NVIDIA GeForce RTX ou AMD Radeon compatível com Direct3D 12. DLSS é exclusivo do caminho NVIDIA; em AMD/Intel o port seleciona FidelityFX/FSR quando disponível.
- Internet na primeira inicialização para obter componentes gráficos oficiais que estejam faltando.
- Sua própria cópia legal do jogo, Xbox Series build v1.0.2.1, contendo `game_scarlett_master.exe`.
- Faça backup dos saves antes de trocar de versão.

O repositório e os arquivos do release não contêm o jogo, seus executáveis, mapas, texturas ou outros dados protegidos.

## 2. Extrair o pacote

1. Baixe `BRAVIce-Caminos-v1.0.zip`.
2. Clique com o botão direito e escolha **Extrair Tudo...**.
3. Extraia para uma pasta simples, por exemplo `D:\Jogos`.
4. Não extraia por cima de uma instalação antiga. Use uma pasta nova.

A estrutura esperada é:

```text
D:\Jogos\
├─ BRAVIce-Caminos-v1.0\
│  ├─ scripts\
│  │  └─ play-foxhound.ps1
│  ├─ target\
│  │  └─ release\
│  │     └─ bravice.exe
│  ├─ game.ico                  <- ícone da janela/barra de tarefas/Alt+Tab do jogo
│  ├─ bravice-settings.txt
│  ├─ runtime-tag.txt
│  ├─ LEIA-ME-PRIMEIRO.md
│  └─ README.md
└─ BRA.VIce.exe
```

O arquivo `game.ico` define o ícone do jogo em execução (janela, barra de tarefas e Alt+Tab). Ele não altera o ícone do lançador `BRA.VIce.exe`, que continua usando `launcher/app.ico`.

O nome externo da pasta pode variar conforme o local escolhido. O importante é selecionar a pasta que contém diretamente a pasta `scripts`.

## 3. Configurar o lançador

1. Dê dois cliques em `BRA.VIce.exe`.
2. Se o Windows exibir o aviso de aplicativo não reconhecido, confira se o arquivo veio deste release. O executável não é assinado; se decidir executá-lo, use **Mais informações → Executar assim mesmo**.
3. Na primeira configuração, selecione a pasta do port, isto é, a pasta que contém `scripts\play-foxhound.ps1`.
4. Quando solicitado, selecione o arquivo `game_scarlett_master.exe` da sua própria instalação do jogo. Não mova nem copie o executável do jogo para dentro do port.
5. Volte à tela inicial e use **JOGAR**.

Se o lançador já guardou um caminho antigo, abra **Ferramentas → Pasta do port** para selecionar a pasta desta versão, ou use **Configurar de novo**.

## 4. Perfil inicial Caminos

O arquivo `bravice-settings.txt` já vem com estes valores, aplicados na inicialização:

```ini
# Saved by the F1 menu; applied over the play settings at every start (an empty value: unset).
BRAVICE_SUBMIT_SPLIT=1
BRAVICE_AMBIENT_SPECULAR=0
BRAVICE_MENU_S_RES=540
BRAVICE_FPS_LINE=0
BRAVICE_MENU_RES=1080to1440
BRAVICE_MENU_FPS=1000
BRAVICE_MENU_CONSOLE=series-s
BRAVICE_MENU_DLSS=performance
BRAVICE_MENU_FG_TYPE=auto
BRAVICE_MENU_FRAMEGEN=0
```

- `BRAVICE_AMBIENT_SPECULAR=0`: desativa o caminho de ambient specular.
- `BRAVICE_MENU_RES=1080to1440`: seleciona a opção de cena 1080p ampliada para saída 1440p, quando aplicável ao perfil escolhido.
- `BRAVICE_MENU_FPS=1000`: sem limite artificial de FPS imposto pelo port.
- `BRAVICE_MENU_CONSOLE=series-s`: perfil Series S, mais conservador em resolução e uso de memória.
- `BRAVICE_MENU_DLSS=performance`: DLSS Performance em GPUs NVIDIA compatíveis.
- `BRAVICE_MENU_FRAMEGEN=0`: geração de quadros desligada.

O menu F1 pode salvar novos valores neste arquivo. As escolhas explícitas feitas no lançador ou na linha de comando podem ter precedência sobre valores salvos, conforme a opção.

## 5. Primeira inicialização e preparação

1. Clique em **JOGAR** e aguarde a janela de preparação.
2. Se os arquivos DLSS estiverem ausentes e a GPU for NVIDIA compatível, o port poderá obtê-los diretamente da distribuição oficial da NVIDIA.
3. Componentes FidelityFX/FSR, quando necessários, são obtidos da distribuição oficial da AMD.
4. O port prepara ou aquece shaders e pipelines. A primeira preparação pode demorar bastante e usar intensamente a CPU. Não feche a janela durante o processo.
5. Quando a preparação terminar, o jogo será iniciado. Nas execuções seguintes, caches já preparados reduzem parte do trabalho inicial.

No Windows 10, o port pode oferecer o Direct3D 12 Agility SDK da Microsoft, pois alguns caminhos de shader exigem Shader Model 6.6. O arquivo é verificado e fica separado do repositório. No Windows 11, normalmente é usado o runtime do próprio sistema.

## 6. Teclas e ferramentas durante o jogo

| Tecla | Função |
|---|---|
| **F1** | Menu de opções do BRAVIce. Algumas alterações valem no próximo início. |
| **F3** | Painel de diagnóstico e desempenho. |
| **F11** | Menu de mods, quando habilitado no lançador. |

Use **F1** para ajustar opções gráficas e de desempenho. Se estiver investigando um problema, altere uma opção por vez e reinicie quando o menu indicar que a mudança exige novo início.

## 7. Motores incluídos nesta versão

- **Streaming e integridade de texturas:** controle de slots, uploads concluídos antes da exibição, rechecagem tardia de texturas bindless e acompanhamento de aliases de memória. O objetivo é reduzir texturas pretas, cinzas ou incompletas.
- **Read-back de texturas:** devolve à memória do jogo resultados que foram escritos pela GPU e também são consultados pela CPU, importante para sistemas como mapas de altura e deslocamento.
- **Uploads antecipados:** fila de cópia opcional para preparar texturas antes de serem solicitadas pelo desenho. É um caminho de teste e vem desligado por padrão.
- **LOD sob pressão de VRAM:** níveis menores podem servir como fallback quando o orçamento da placa aperta. Este caminho segue em desenvolvimento.
- **Tradução de shaders:** converte shaders do formato do Xbox para o Direct3D 12 do PC, com correções de wave/quad, recursos, sombras, água e outros casos específicos.
- **Cache e aquecimento de pipelines:** reaproveita traduções e prepara pipelines usados anteriormente para reduzir esperas em sessões futuras.
- **Submissão e relay paralelos:** separa preparação, envio e cópias, distribuindo trabalho entre threads para reduzir gargalos de CPU.
- **Orçamento de memória da GPU:** acompanha o orçamento DXGI, gerencia buffers e uploads e procura preservar espaço para os recursos gráficos ativos.
- **Cache em SSD:** opção de cache de dados de streaming já descompactados, fora da pasta do projeto, para reduzir trabalho repetido em execuções futuras.
- **Backends NVIDIA/AMD:** DLSS e geração de quadros NVIDIA nas GPUs compatíveis; FidelityFX/FSR nos dispositivos que anunciam suporte.

A presença de um recurso no código não significa que todos os caminhos estejam ativados por padrão nem que tenham validação visual completa em todas as GPUs. O README mantém as limitações e o estado de validação conhecidos.

## 8. Recomendações e problemas conhecidos

- Em GPUs com 8 GB de VRAM ou PCs com 16 GB de RAM, mantenha o perfil Series S e a geração de quadros desligada como ponto de partida.
- A geração de quadros e os upscalers podem consumir memória adicional. Resultados variam por GPU, driver, cena e resolução.
- Texturas distantes podem demorar a aparecer em cenários de pressão de VRAM; flicker, reflexos e materiais específicos ainda podem depender do driver e do cenário.
- Se houver tela preta, travamento ou artefatos, teste primeiro sem Frame Generation e sem alterações experimentais. Evite mudar várias opções ao mesmo tempo.

## 9. Logs para pedir ajuda

Os logs ficam em:

- `%LOCALAPPDATA%\bravice\logs`
- `%LOCALAPPDATA%\BRAVIce\data\7952987A\crashes.log`, quando criado.

Anexe o log mais recente da execução que apresentou o problema e informe GPU, quantidade de RAM, versão do Windows e perfil usado. Revise os caminhos pessoais presentes nos logs antes de publicá-los.

---

BRAVIce é um projeto comunitário independente. Não é afiliado à Rockstar Games, Microsoft, NVIDIA ou AMD. Marcas, bibliotecas e componentes de terceiros pertencem aos seus respectivos titulares. Consulte o README e a licença GPL-3.0-or-later para créditos, origens e condições de redistribuição.
