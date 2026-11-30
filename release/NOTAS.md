# v3.4.0-pre1: otimização e gráficos no talo

> ⚠️ **Versão de teste.** As duas correções de terreno passaram nos testes automáticos, mas **ainda não foram verificadas dentro do jogo**. A versão estável continua sendo a [v3.3.2](https://github.com/0moonknight/BR_Matport-VI_Nvidia_AMD/releases/tag/v3.3.2).

---

## 1. O que baixar

Baixe **só estes 2 arquivos**, na lista **Assets** no fim desta página:

| Arquivo | O que é |
|---|---|
| **`BRA.VIce.exe`** | O lançador. É o programa que você abre para jogar |
| **`Matport-VI_v3.4.0-pre1.zip`** | A **pasta do port**: contém a pasta `scripts` e o `victory.exe` desta versão |

**Não precisa baixar** os outros: `victory.exe` (já está dentro do zip), os arquivos `.sha256` (só para conferir o download) e os "Source code" (código-fonte).

## 2. Antes de começar

- Windows 10 ou 11 (64 bits) e um SSD.
- 32 GB de RAM recomendados. Com 16 GB, use **Series S**.
- Placa NVIDIA RTX, ou AMD Radeon RX 6000/7000, com 8 GB de VRAM ou mais.
- Internet no primeiro início.
- **A sua própria cópia do jogo, obtida legalmente** (build de Xbox Series v1.0.2.1), com o arquivo `game_scarlett_master.exe`. Este projeto **não distribui arquivos do jogo** e não ensina a obtê-los.
- Faça uma cópia dos seus saves antes de testar.

## 3. Extrair o zip (onde fica a pasta `scripts`)

1. Clique com o botão direito em `Matport-VI_v3.4.0-pre1.zip` e escolha **Extrair Tudo...**
2. No campo de destino, escreva uma pasta simples, por exemplo `D:\Jogos`, e clique em **Extrair**.
3. O resultado deve ficar assim:

```text
D:\Jogos\
├─ BRA.VIce.exe                  <- o lançador (pode ficar aqui ou onde preferir)
└─ Matport-VI\                   <- ESTA é a "pasta do port"
   ├─ scripts\                   <- a pasta "scripts" fica aqui
   │  └─ play-foxhound.ps1       <- o lançador confere se este arquivo existe
   ├─ target\release\victory.exe <- o programa desta versão
   ├─ victory-settings.txt       <- os ajustes desta versão
   ├─ runtime-tag.txt            <- NÃO apague
   └─ LEIA-ME-PRIMEIRO.md        <- este texto
```

Se o Windows criar uma pasta a mais (`Matport-VI_v3.4.0-pre1\Matport-VI\`), tudo bem: a pasta do port é sempre **a que tem a pasta `scripts` logo dentro**.

> Extraia em uma **pasta nova**. Não extraia por cima de uma versão antiga.

## 4. Abrir o BRA VIce e selecionar as pastas

Dê dois cliques em `BRA.VIce.exe`. O Windows pode avisar que o programa é desconhecido (ele não é assinado): clique em **Mais informações** e depois em **Executar assim mesmo**. Faça isso só com o arquivo baixado desta página.

O lançador pede duas coisas, nesta ordem:

| # | O lançador pede | O que selecionar | Exemplo |
|---|---|---|---|
| 1 | **A pasta do port** | A pasta `Matport-VI`, a que **tem `scripts` dentro**. Não entre na pasta `scripts`: selecione a de cima | `D:\Jogos\Matport-VI` |
| 2 | **`game_scarlett_master.exe`** | O arquivo que está na pasta da **sua cópia do jogo**. Deixe-o onde está: não copie nada para a pasta do port | `E:\MeuJogo\game_scarlett_master.exe` (o seu caminho será outro) |

- Apareceu **"Esta pasta não contém scripts\play-foxhound.ps1"**? Você escolheu a pasta errada. Volte ao passo 3 e escolha a que tem `scripts` dentro.
- O lançador só aceita o arquivo com o nome exato `game_scarlett_master.exe`.

### Já usava o BRA VIce?

Ele lembra da pasta antiga e **não vai perguntar de novo**. Abra a aba **Ferramentas** e use **Pasta do port** para escolher a pasta nova (ou **Configurar de novo**, que pergunta as duas coisas).

## 5. Depois de selecionar as pastas

1. Na aba **Início**, escolha **Series S** (recomendado para placa de 8 GB ou PC com 16 GB de RAM).
2. Na aba **Desempenho**:
   - **DLSS**: *Desempenho* (somente NVIDIA);
   - **Geração de quadros**: **Desligada** em placas de 8 GB. Ela ocupa memória da placa e deixa menos espaço para as texturas.
   - Em placas AMD, DLSS e geração de quadros ficam desligados sozinhos.
3. Volte ao **Início** e clique em **JOGAR**.
4. **Na primeira vez, espere.** Uma janela mostra o andamento:
   - em placas NVIDIA, os arquivos do DLSS são baixados do GitHub oficial da NVIDIA (cerca de 70 MB);
   - depois vem a **preparação dos shaders**. Pode levar de dezenas de minutos a algumas horas e usa quase todo o processador. **Não feche a janela** e não jogue outra coisa enquanto isso.
5. O jogo abre sozinho. Nas próximas vezes é só clicar em **JOGAR**.

### Teclas dentro do jogo

| Tecla | Função |
|---|---|
| **F1** | Menu de opções (algumas valem só no próximo início) |
| **F3** | Painel de desempenho |
| **F11** | Menu de mods, se você o ligou no lançador |

---

## O que mudou em relação à v3.3.2

### Desempenho
- As submissões para a placa passaram a ser enviadas por uma thread própria, enquanto a seguinte é preparada.
- A consulta à vigilância de memória começa mais cedo, e as proteções de memória são feitas em lote.
- Passos feitos na placa para reduzir esperas da CPU, e ajustes de cálculo nos shaders.
- Ideias e correções portadas de [foxhound](https://github.com/readmet3xt-lab/foxhound), [victory-amd](https://github.com/eikkapine/victory-amd) e dos demais projetos creditados no README.

**Medição (um só PC: Ryzen 5 3600, RTX 5060 8 GB, cidade):** a última etapa (envio em thread própria) usou cerca de **10 a 15% menos tempo por quadro** em cenas pesadas do que a versão de teste anterior, comparando duas sessões de jogo. Mesmo assim, as áreas pesadas ficaram em torno de **9 a 12 fps** nesse PC. Não há medição direta contra a v3.3.2, e nada disso foi testado em placa AMD.

### Gráficos
- **Chão preto no terreno:** os pedidos de terreno no formato `(n, 0, 0)` não desenhavam nada. Agora desenham. *(ainda não verificado em jogo)*
- **Tabela de páginas do terreno:** podia nunca receber memória na placa, repetindo um mesmo pedaço de textura no chão. Corrigido. *(ainda não verificado em jogo)*
- Novo perfil visual no `victory-settings.txt` (luz ambiente, limpeza de cor e raios), que foi o preferido nos testes.

## Problemas conhecidos
- Foi vista **uma travada de cerca de 8 segundos** com a memória da placa quase cheia. Não está corrigida; agora o log registra quando acontece.
- Em placas de 8 GB, algumas texturas podem demorar ou não carregar ao longe.
- O primeiro **JOGAR** prepara os shaders de novo. Se você voltar para a v3.3.2, ela também pode precisar preparar parte deles outra vez.

## Se algo der errado

Abra o `victory-settings.txt` da pasta do port no Bloco de Notas:

| Sintoma | O que fazer |
|---|---|
| Cores estranhas (objetos esverdeados, casas muito escuras) | Apague as linhas `VICTORY_AMBIENT_SPECULAR`, `VICTORY_AMBIENT_CHROMA_SCRUB` e `VICTORY_BVH_MISS` |
| Travamentos, fechamentos ou imagem piscando (principalmente em AMD) | Apague as linhas `VICTORY_SUBMIT_SPLIT`, `VICTORY_ASK_FIRST`, `VICTORY_OFF_LINE` e `VICTORY_PLACED_FILLS` |
| Problema novo no chão ou no terreno | Acrescente `VICTORY_MESH_ONE_DIM=0` e `VICTORY_UNORDERED_NOW_KB=0` |
| Nada resolve | Volte para a v3.3.2 |

**Para relatar um problema:** aba **Ferramentas** → abrir os logs, e anexe o log mais novo (pasta `%LOCALAPPDATA%\victory\logs`). Diga sua placa, versão do Windows e quanta RAM o PC tem. O log contém caminhos de pastas do seu PC; revise antes de publicar.

---

O código-fonte desta versão está nesta tag, sob a licença GPL-3.0. O projeto não tem vínculo com os criadores ou a distribuidora do jogo, nem com a NVIDIA ou a AMD.
