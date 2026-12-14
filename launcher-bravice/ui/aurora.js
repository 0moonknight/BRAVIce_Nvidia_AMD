/* Seamless 3-Layer Continuous-Field GTA VI Vice Nights Aurora (flipped to bottom horizon):
   Cohesive Leonida Night palette:
   #2563EB (Midnight Blue) -> #7C3AED (Electric Violet) -> #D946EF (Vice Orchid) -> #06B6D4 (Miami Cyan)
   Evaluates the exact multi-layer smoothstep curtain field on a 128x64 buffer (~0.15ms/frame)
   upscaled silky-smoothly by the GPU compositor with mix-blend-mode: screen -> zero stripes,
   zero CSS blur overhead, zero WebGL2 driver quirks, locked to monitor VSync FPS. */
(function () {
  const PALETTE = [
    [37 / 255,  99 / 255, 235 / 255], // Midnight Blue (#2563EB)
    [124 / 255, 58 / 255, 237 / 255], // Electric Violet (#7C3AED)
    [217 / 255, 70 / 255, 239 / 255], // Vice Orchid (#D946EF)
    [6 / 255,  182 / 255, 212 / 255], // Miami Ocean Cyan (#06B6D4)
  ];

  function samplePalette(t, out, idx) {
    const u = (t < 0 ? 0 : t > 1 ? 1 : t) * (PALETTE.length - 1);
    const i = u >= PALETTE.length - 1 ? PALETTE.length - 2 : (u | 0);
    let f = u - i;
    f = f * f * (3 - 2 * f);
    const a = PALETTE[i], b = PALETTE[i + 1];
    out[idx]     = a[0] + (b[0] - a[0]) * f;
    out[idx + 1] = a[1] + (b[1] - a[1]) * f;
    out[idx + 2] = a[2] + (b[2] - a[2]) * f;
  }

  function initAurora() {
    const canvas = document.getElementById('aurora-canvas');
    if (!canvas) return;
    const ctx = canvas.getContext('2d', { alpha: false });
    if (!ctx) return;

    const W = 128, H = 64;
    canvas.width = W;
    canvas.height = H;
    window.__auroraMode = 'field-gpu';

    const img = ctx.createImageData(W, H);
    const data = img.data;
    // Alpha is always 255; screen blend makes rgb(0,0,0) 100% transparent with zero banding
    for (let i = 3; i < data.length; i += 4) data[i] = 255;

    // Pre-allocated per-column buffers (zero GC pressure per frame!)
    const LAYERS = [
      { height: 0.44, amp1: 0.13, amp2: 0.065, soft: 0.20, alpha: 0.54, speed: 1.00, phase: 0.0, cShift:  0.00 },
      { height: 0.56, amp1: 0.16, amp2: 0.080, soft: 0.30, alpha: 0.34, speed: 0.74, phase: 2.3, cShift:  0.09 },
      { height: 0.32, amp1: 0.10, amp2: 0.055, soft: 0.16, alpha: 0.42, speed: 1.28, phase: 4.5, cShift: -0.07 },
    ];
    const hem   = [new Float32Array(W), new Float32Array(W), new Float32Array(W)];
    const lobe  = [new Float32Array(W), new Float32Array(W), new Float32Array(W)];
    const col3  = [new Float32Array(W * 3), new Float32Array(W * 3), new Float32Array(W * 3)];

    let paused = false;
    let clock = 0;
    let reveal = 0.30;
    let last = performance.now();
    let mx = 0.5, tx = 0.5, reach = 0, inside = false;

    window.__setAuroraPaused = p => {
      paused = !!p;
      if (!paused) last = performance.now();
    };
    window.addEventListener('pointermove', e => {
      inside = true;
      tx = e.clientX / Math.max(1, window.innerWidth);
    }, { passive: true });
    window.addEventListener('pointerleave', () => { inside = false; });

    function frame(now) {
      requestAnimationFrame(frame);
      if (paused) return;

      const dt = Math.min(0.05, Math.max(0.001, (now - last) / 1000));
      last = now;
      clock += dt * 1.50;
      if (reveal < 1) reveal = Math.min(1, reveal + dt / 1.15);

      const follow = 1 - Math.exp(-dt / 0.35);
      if (inside) mx += (tx - mx) * follow;
      reach += ((inside ? 1 : 0) - reach) * (1 - Math.exp(-dt / (inside ? 0.55 : 0.9)));

      const inv = 1 - reveal;
      const rev = 1 - inv * inv * inv;

      // 1. Precompute organic flowing curtain wave, swaying lobes, and color per column
      for (let k = 0; k < 3; k++) {
        const L = LAYERS[k];
        const p = clock * L.speed;
        const hk = hem[k], lk = lobe[k], ck = col3[k];
        const cWave = 0.11 * Math.sin(p * 0.28 + k * 2.1) + L.cShift;

        for (let x = 0; x < W; x++) {
          const u = x / (W - 1);
          const warp = Math.sin(u * 4.1 + p * 0.46 + L.phase) * 0.55
                     + Math.cos(u * 6.8 - p * 0.34 + L.phase * 1.3) * 0.45;
          const wave = Math.sin(u * 5.2 + warp * 0.90 - p * 0.66 + L.phase) * L.amp1
                     + Math.sin(u * 10.6 - warp * 0.65 + p * 0.88 + L.phase * 0.6) * L.amp2;

          const dx = (u - mx) / 0.19;
          const bump = reach * Math.exp(-dx * dx) * (k === 0 ? 0.14 : 0.065);

          hk[x] = (L.height + wave + bump) * rev;
          lk[x] = (0.80 + 0.20 * Math.sin(u * 11.5 - p * 0.72 + L.phase + k * 1.7)) * L.alpha * rev * (1 + bump * 1.6);
          samplePalette(u + cWave, ck, x * 3);
        }
      }

      // 2. Evaluate continuous smoothstep Aurora field across 128x64 pixels
      const low0 = -LAYERS[0].soft, invSpan0 = 1 / (0.44 + LAYERS[0].soft * 1.6);
      const low1 = -LAYERS[1].soft, invSpan1 = 1 / (0.44 + LAYERS[1].soft * 1.6);
      const low2 = -LAYERS[2].soft, invSpan2 = 1 / (0.44 + LAYERS[2].soft * 1.6);
      const h0 = hem[0], h1 = hem[1], h2 = hem[2];
      const l0 = lobe[0], l1 = lobe[1], l2 = lobe[2];
      const c0 = col3[0], c1 = col3[1], c2 = col3[2];

      let ptr = 0;
      for (let y = 0; y < H; y++) {
        const yn = 1 - y / (H - 1); // 0 at bottom edge, 1 at top of 54% band
        // Guarantee seamless fade to 0 before top edge of canvas (zero horizontal cutoff ever)
        let topFade = (1 - yn) / 0.22;
        if (topFade > 1) topFade = 1;
        else if (topFade < 0) topFade = 0;
        else topFade = topFade * topFade * (3 - 2 * topFade);

        // Subtle atmospheric intensity lift near the very bottom horizon
        const horizonBoost = (0.92 + 0.22 * (1 - yn)) * topFade;

        for (let x = 0; x < W; x++) {
          let cr = 0, cg = 0, cb = 0;
          const x3 = x * 3;

          // Layer 0 (primary vibrant curtain)
          let r0 = h0[x] - yn;
          if (r0 > low0) {
            let t = (r0 - low0) * invSpan0;
            if (t > 1) t = 1;
            const s = t * t * (3 - 2 * t);
            const a = s * s * l0[x];
            cr = c0[x3] * a;
            cg = c0[x3 + 1] * a;
            cb = c0[x3 + 2] * a;
          }

          // Layer 1 (higher misty violet/cyan veil)
          let r1 = h1[x] - yn;
          if (r1 > low1) {
            let t = (r1 - low1) * invSpan1;
            if (t > 1) t = 1;
            const s = t * t * (3 - 2 * t);
            const a = s * s * l1[x];
            cr = 1 - (1 - cr) * (1 - c1[x3] * a);
            cg = 1 - (1 - cg) * (1 - c1[x3 + 1] * a);
            cb = 1 - (1 - cb) * (1 - c1[x3 + 2] * a);
          }

          // Layer 2 (low luminous horizon ribbon)
          let r2 = h2[x] - yn;
          if (r2 > low2) {
            let t = (r2 - low2) * invSpan2;
            if (t > 1) t = 1;
            const s = t * t * (3 - 2 * t);
            const a = s * s * l2[x];
            cr = 1 - (1 - cr) * (1 - c2[x3] * a);
            cg = 1 - (1 - cg) * (1 - c2[x3 + 1] * a);
            cb = 1 - (1 - cb) * (1 - c2[x3 + 2] * a);
          }

          let rr = cr * horizonBoost * 255;
          let gg = cg * horizonBoost * 255;
          let bb = cb * horizonBoost * 255;
          data[ptr]     = rr > 255 ? 255 : rr | 0;
          data[ptr + 1] = gg > 255 ? 255 : gg | 0;
          data[ptr + 2] = bb > 255 ? 255 : bb | 0;
          ptr += 4;
        }
      }

      ctx.putImageData(img, 0, 0);
    }

    requestAnimationFrame(frame);
  }

  window.addEventListener('DOMContentLoaded', initAurora);
})();
