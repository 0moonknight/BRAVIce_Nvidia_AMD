# Estabilização de iluminação temporal e reflexos

Esta alteração inicial atua em dois pontos do substituto de iluminação indireta em `crates/bravice-gpu/src/ambient.rs`.

## Mudanças

- O filtro temporal da média de radiância mantém o fator lento de 0,04 em variações pequenas, mas aumenta a resposta até 0,75 quando a luminância muda abruptamente. A comparação usa razão logarítmica, portanto responde de forma simétrica a transições claro→escuro e escuro→claro.
- A reconstrução dos reflexos agora reduz amostras de probes que atravessam descontinuidades fortes de profundidade. Se todos os quatro vizinhos forem rejeitados, mantém o resultado original do passe de miss, evitando divisão por zero e contaminação por NaN.

## Limites conhecidos

- Isto não altera os mapas de sombra nativos do jogo nem comprova corrigir o atraso de carregamento das shadow maps após cortes de cena. Esse caminho precisa de instrumentação própria para identificar cache, invalidação, clear e sincronização.
- A iluminação indireta substituta continua respeitando `BRAVICE_AMBIENT`; não é ativada à força por esta alteração. Reflexos substitutos continuam respeitando `BRAVICE_AMBIENT_SPECULAR`.
- A mudança não ativa o construtor BVH experimental.
- Nenhum ganho de FPS ou correção visual é declarado antes de CI e testes A/B em cenas equivalentes.

## Validação

Testes adicionados para a resposta temporal simétrica e limitada, e para a rejeição de amostras de reflexo em descontinuidades de profundidade. A compilação HLSL e os testes Rust ainda precisam ser confirmados pelo CI.
