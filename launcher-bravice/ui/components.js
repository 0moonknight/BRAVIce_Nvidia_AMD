/* BRA VIce UI Component Library (native GPU WebView2 ports of React components):
   1. createSpecularButton  - WebGL2 SDF rim-light + automatic Canvas2D perimeter fallback
   2. createLatticeLoader   - 3x3 / 4x4 animated matrix loader + monotonic timer + done/error morph
   3. createStatusMark      - SVG spring-morphed progress/spinner ring + checkmark/cross + strikethrough */
(function () {
  const clamp = (v, min, max) => Math.min(max, Math.max(min, v));
  const clamp01 = v => clamp(v, 0, 1);
  const wrap = v => v - Math.floor(v);
  const TAU = Math.PI * 2;

  /* =========================================================================
     1. SPECULAR BUTTON (exact React shader + Canvas2D perimeter fallback)
     ========================================================================= */
  const SB_PAD = 24;
  const SB_VERTEX = `#version 300 es
in vec2 aPosition;
void main() {
  gl_Position = vec4(aPosition, 0.0, 1.0);
}`;

  const SB_FRAGMENT = `#version 300 es
precision highp float;
uniform vec2 uCenter;
uniform vec2 uHalf;
uniform float uRadius;
uniform float uPx;
uniform float uSpot;
uniform vec2 uEntry;
uniform vec3 uLineColor;
uniform vec3 uBaseColor;
uniform float uIntensity;
uniform vec2 uWindow;
uniform float uThickness;
uniform float uGlow;
out vec4 outColor;

float roundedBox(vec2 p, vec2 b, float r) {
  vec2 q = abs(p) - b + r;
  return length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - r;
}

float loopPosition(vec2 p, vec2 b, float r) {
  vec2 inner = b - r;
  float arc = 1.5707963 * r;
  float quarter = inner.x + inner.y + arc;
  vec2 a = abs(p);
  vec2 q = a - inner;
  float s = q.x > 0.0 && q.y > 0.0
    ? inner.y + atan(q.y, q.x) * r
    : (q.x > q.y ? min(a.y, inner.y) : inner.y + arc + inner.x - min(a.x, inner.x));
  if (p.x < 0.0) s = p.y >= 0.0 ? 2.0 * quarter - s : 2.0 * quarter + s;
  else if (p.y < 0.0) s = 4.0 * quarter - s;
  return s / max(4.0 * quarter, 0.0001);
}

float lobe(float position, float center) {
  float gap = abs(fract(position - center + 0.5) - 0.5);
  return 1.0 - smoothstep(uWindow.x, uWindow.x + uWindow.y, gap);
}

void main() {
  vec2 p = gl_FragCoord.xy - uCenter;
  float d = roundedBox(p, uHalf, uRadius);
  float position = loopPosition(p, uHalf, uRadius);
  float key = lobe(position, uSpot);
  float back = lobe(position, uSpot + 0.5);
  float streak = key + back * 0.45;
  float width = max(uThickness * uPx * mix(1.0, max(key, back), 0.6), 0.35);
  float band = smoothstep(-width - 0.6, -width + 0.6, d) * (1.0 - smoothstep(-0.6, 0.6, d));
  float hair = smoothstep(-uPx - 0.6, -uPx + 0.6, d) * (1.0 - smoothstep(-0.6, 0.6, d));
  float inside = 1.0 - smoothstep(-0.6, 0.6, d);
  vec2 pool = (p - uEntry) / (uHalf.y * vec2(1.6, 1.1));
  float glow = streak * 0.22 * exp(-abs(d + width * 0.5) / (5.5 * uPx)) + inside * 0.11 * exp(-dot(pool, pool));
  float light = clamp((band * streak + glow * uGlow) * uIntensity, 0.0, 1.0);
  vec4 base = vec4(uBaseColor, 1.0) * hair * 0.55;
  outColor = vec4(uLineColor, 1.0) * light + base * (1.0 - light);
}`;

  const SB_UNIFORMS = [
    'uCenter', 'uHalf', 'uRadius', 'uPx', 'uSpot', 'uEntry',
    'uLineColor', 'uBaseColor', 'uIntensity', 'uWindow', 'uThickness', 'uGlow'
  ];

  function sbLoopPosition(x, y, halfX, halfY, r) {
    const innerX = halfX - r;
    const innerY = halfY - r;
    const arc = (Math.PI / 2) * r;
    const quarter = innerX + innerY + arc;
    const ax = Math.abs(x);
    const ay = Math.abs(y);
    const qx = ax - innerX;
    const qy = ay - innerY;
    let s;
    if (qx > 0 && qy > 0) s = innerY + Math.atan2(qy, qx) * r;
    else if (qx > qy) s = Math.min(ay, innerY);
    else s = innerY + arc + innerX - Math.min(ax, innerX);
    if (x < 0) s = y >= 0 ? 2 * quarter - s : 2 * quarter + s;
    else if (y < 0) s = 4 * quarter - s;
    return wrap(s / Math.max(4 * quarter, 0.0001));
  }

  function sbRimPoint(position, halfX, halfY, r) {
    const innerX = halfX - r;
    const innerY = halfY - r;
    const arc = (Math.PI / 2) * r;
    const quarter = innerX + innerY + arc;
    let s = wrap(position) * 4 * quarter;
    let signX = 1, signY = 1;
    if (s > 3 * quarter) { s = 4 * quarter - s; signY = -1; }
    else if (s > 2 * quarter) { s -= 2 * quarter; signX = -1; signY = -1; }
    else if (s > quarter) { s = 2 * quarter - s; signX = -1; }
    let x = innerX - (s - innerY - arc);
    let y = halfY;
    if (s <= innerY) { x = halfX; y = s; }
    else if (s <= innerY + arc) {
      const angle = (s - innerY) / Math.max(r, 0.0001);
      x = innerX + Math.cos(angle) * r;
      y = innerY + Math.sin(angle) * r;
    }
    return [x * signX, y * signY];
  }

  function parseHexRgb(hex) {
    const m = /^#?([0-9a-f]{6})$/i.exec(String(hex).trim());
    if (!m) return [1, 1, 1];
    const v = parseInt(m[1], 16);
    return [((v >> 16) & 255) / 255, ((v >> 8) & 255) / 255, (v & 255) / 255];
  }

  function roundRectPath(ctx, x, y, w, h, r) {
    const rr = Math.min(r, w / 2, h / 2);
    ctx.beginPath();
    ctx.moveTo(x + rr, y);
    ctx.arcTo(x + w, y, x + w, y + h, rr);
    ctx.arcTo(x + w, y + h, x, y + h, rr);
    ctx.arcTo(x, y + h, x, y, rr);
    ctx.arcTo(x, y, x + w, y, rr);
    ctx.closePath();
  }

  function attachSpecularButton(button, opts = {}) {
    if (!button) return null;
    const s = {
      radius: opts.radius ?? 14,
      lineColor: opts.lineColor ?? '#fdf4ff',
      baseColor: opts.baseColor ?? '#c084fc',
      intensity: opts.intensity ?? 1.25,
      idleIntensity: clamp01(opts.idleIntensity ?? 0.55),
      shineSize: opts.shineSize ?? 14,
      shineFade: opts.shineFade ?? 38,
      thickness: opts.thickness ?? 1.55,
      glow: opts.glow ?? 1.15,
      speed: opts.speed ?? 0.44,
      followMouse: opts.followMouse ?? true,
      proximity: Math.max(1, opts.proximity ?? 260),
      autoAnimate: opts.autoAnimate ?? true,
    };

    button.classList.add('specular-button');
    button.style.setProperty('--sb-radius', `${s.radius}px`);

    let canvas = button.querySelector('.specular-button__light');
    if (!canvas) {
      canvas = document.createElement('canvas');
      canvas.className = 'specular-button__light';
      canvas.setAttribute('aria-hidden', 'true');
      button.prepend(canvas);
    }
    let label = button.querySelector('.specular-button__label');
    if (!label) {
      label = document.createElement('span');
      label.className = 'specular-button__label';
      button.appendChild(label);
    }

    // Try exact WebGL2 shader first, with automatic Canvas2D perimeter rim fallback
    let useWebGL = false;
    let gl = null, program = null, vao = null, uniforms = {};
    let ctx2d = null;

    function initCanvas2D() {
      useWebGL = false;
      const fresh = canvas.cloneNode(false);
      canvas.replaceWith(fresh);
      canvas = fresh;
      ctx2d = canvas.getContext('2d');
      measure();
    }

    try {
      gl = canvas.getContext('webgl2', { alpha: true, premultipliedAlpha: true, antialias: false, depth: false, stencil: false });
      if (gl && !gl.isContextLost()) {
        const compile = (type, src) => {
          const sh = gl.createShader(type);
          if (!sh) return null;
          gl.shaderSource(sh, src);
          gl.compileShader(sh);
          if (gl.getShaderParameter(sh, gl.COMPILE_STATUS)) return sh;
          gl.deleteShader(sh);
          return null;
        };
        const vs = compile(gl.VERTEX_SHADER, SB_VERTEX);
        const fs = compile(gl.FRAGMENT_SHADER, SB_FRAGMENT);
        program = gl.createProgram();
        if (vs && fs && program) {
          gl.attachShader(program, vs);
          gl.attachShader(program, fs);
          gl.bindAttribLocation(program, 0, 'aPosition');
          gl.linkProgram(program);
          gl.deleteShader(vs);
          gl.deleteShader(fs);
          if (gl.getProgramParameter(program, gl.LINK_STATUS)) {
            for (const name of SB_UNIFORMS) uniforms[name] = gl.getUniformLocation(program, name);
            const buf = gl.createBuffer();
            vao = gl.createVertexArray();
            gl.bindVertexArray(vao);
            gl.bindBuffer(gl.ARRAY_BUFFER, buf);
            gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([-1, -1, 3, -1, -1, 3]), gl.STATIC_DRAW);
            gl.enableVertexAttribArray(0);
            gl.vertexAttribPointer(0, 2, gl.FLOAT, false, 0, 0);
            gl.bindVertexArray(null);
            useWebGL = true;
            canvas.addEventListener('webglcontextlost', e => { e.preventDefault(); initCanvas2D(); });
          }
        }
      }
    } catch {}
    if (!useWebGL) initCanvas2D();

    const lineRgb = parseHexRgb(s.lineColor);
    const baseRgb = parseHexRgb(s.baseColor);
    const lineCss = `rgb(${Math.round(lineRgb[0]*255)},${Math.round(lineRgb[1]*255)},${Math.round(lineRgb[2]*255)})`;
    const baseCss = `rgb(${Math.round(baseRgb[0]*255)},${Math.round(baseRgb[1]*255)},${Math.round(baseRgb[2]*255)})`;

    const view = { width: 1, height: 1, ratio: 1 };
    const pointer = { x: 0, y: 0, known: false };
    const state = { spot: 0, level: 0, press: 0, ready: false };
    let raf = 0, last = 0, visible = true, paused = false;

    const cornerRadius = () => Math.min(s.radius, view.width / 2, view.height / 2);
    const restSpot = () => {
      const r = cornerRadius();
      const inset = r * (1 - Math.SQRT1_2);
      return sbLoopPosition(inset - view.width / 2, view.height / 2 - inset, view.width / 2, view.height / 2, r);
    };

    const aim = () => {
      if (!s.followMouse || button.disabled || !pointer.known) return null;
      const rect = button.getBoundingClientRect();
      if (rect.width < 2 || rect.height < 2) return null;
      const scale = rect.width / view.width || 1;
      const halfX = view.width / 2, halfY = view.height / 2;
      const x = (pointer.x - rect.left - rect.width / 2) / scale;
      const y = (rect.top + rect.height / 2 - pointer.y) / scale;
      const distance = Math.hypot(Math.max(Math.abs(x) - halfX, 0), Math.max(Math.abs(y) - halfY, 0));
      const t = clamp01(1 - distance / s.proximity);
      const near = t * t * (3 - 2 * t);
      const nearest = sbLoopPosition(x, y, halfX, halfY, cornerRadius());
      if (distance > 0) return { spot: nearest, near };
      const depth = clamp01(Math.min(halfX - Math.abs(x), halfY - Math.abs(y)) / (halfY * 0.8));
      const sway = restSpot() - (x / halfX) * 0.06 - (y / halfY) * 0.02;
      const offset = sway - nearest - Math.round(sway - nearest);
      return { spot: wrap(nearest + offset * depth * depth * (3 - 2 * depth)), near };
    };

    function drawWebGL() {
      if (gl.isContextLost()) { initCanvas2D(); return; }
      const { width, height } = view;
      const scaleX = canvas.width / (width + SB_PAD * 2);
      const scaleY = canvas.height / (height + SB_PAD * 2);
      gl.viewport(0, 0, canvas.width, canvas.height);
      gl.clearColor(0, 0, 0, 0);
      gl.clear(gl.COLOR_BUFFER_BIT);
      gl.useProgram(program);
      gl.uniform2f(uniforms.uCenter, (SB_PAD + width / 2) * scaleX, (SB_PAD + height / 2) * scaleY);
      gl.uniform2f(uniforms.uHalf, (width / 2) * scaleX, (height / 2) * scaleY);
      gl.uniform1f(uniforms.uRadius, cornerRadius() * scaleX);
      gl.uniform1f(uniforms.uPx, view.ratio);
      const r = cornerRadius();
      const [rimX, rimY] = sbRimPoint(state.spot, width / 2, height / 2, r);
      const len = Math.max(Math.hypot(rimX, rimY), 0.0001);
      const pull = 1 - Math.min(0.35 * (height / 2), len) / len;
      gl.uniform1f(uniforms.uSpot, state.spot);
      gl.uniform2f(uniforms.uEntry, rimX * pull * scaleX, rimY * pull * scaleY);
      gl.uniform3fv(uniforms.uLineColor, lineRgb);
      gl.uniform3fv(uniforms.uBaseColor, baseRgb);
      gl.uniform1f(uniforms.uIntensity, s.intensity * (state.level + state.press * 0.85));
      gl.uniform2f(uniforms.uWindow, s.shineSize / 360 + state.press * 0.07, s.shineFade / 360 + 0.0001);
      gl.uniform1f(uniforms.uThickness, s.thickness);
      gl.uniform1f(uniforms.uGlow, s.glow);
      gl.bindVertexArray(vao);
      gl.drawArrays(gl.TRIANGLES, 0, 3);
      gl.bindVertexArray(null);
    }

    function drawCanvas2D() {
      if (!ctx2d) return;
      const { width, height, ratio } = view;
      const cw = canvas.width, ch = canvas.height;
      ctx2d.setTransform(1, 0, 0, 1, 0, 0);
      ctx2d.clearRect(0, 0, cw, ch);
      ctx2d.scale(ratio, ratio);

      const cx = SB_PAD + width / 2;
      const cy = SB_PAD + height / 2;
      const r = cornerRadius();
      const power = clamp01(s.intensity * (state.level + state.press * 0.85));

      // Subtle hairline base rim
      roundRectPath(ctx2d, SB_PAD + 0.5, SB_PAD + 0.5, width - 1, height - 1, r);
      ctx2d.strokeStyle = baseCss;
      ctx2d.globalAlpha = 0.42;
      ctx2d.lineWidth = 1.1;
      ctx2d.stroke();

      // Primary & opposing specular rim points (note Canvas2D y is flipped relative to GL)
      const [rx1, ry1] = sbRimPoint(state.spot, width / 2, height / 2, r);
      const [rx2, ry2] = sbRimPoint(state.spot + 0.5, width / 2, height / 2, r);
      const px1 = cx + rx1, py1 = cy - ry1;
      const px2 = cx + rx2, py2 = cy - ry2;

      // Soft inner entry glow pool clipped inside button
      ctx2d.save();
      roundRectPath(ctx2d, SB_PAD, SB_PAD, width, height, r);
      ctx2d.clip();
      const poolR = Math.max(width * 0.42, height * 1.45);
      const pool = ctx2d.createRadialGradient(px1, py1, 2, px1, py1, poolR);
      pool.addColorStop(0, `rgba(255,255,255,${(0.32 * power).toFixed(3)})`);
      pool.addColorStop(0.45, `rgba(240,171,252,${(0.14 * power).toFixed(3)})`);
      pool.addColorStop(1, 'rgba(240,171,252,0)');
      ctx2d.globalAlpha = 1;
      ctx2d.fillStyle = pool;
      ctx2d.fillRect(SB_PAD, SB_PAD, width, height);
      ctx2d.restore();

      // Luminous specular rim stroke (key + back lobe)
      const drawArcGlow = (gx, gy, rad, alpha, lw) => {
        const g = ctx2d.createRadialGradient(gx, gy, 1, gx, gy, rad);
        g.addColorStop(0, lineCss);
        g.addColorStop(0.42, `rgba(232,121,249,${(0.65 * alpha).toFixed(3)})`);
        g.addColorStop(1, 'rgba(232,121,249,0)');
        roundRectPath(ctx2d, SB_PAD + 0.6, SB_PAD + 0.6, width - 1.2, height - 1.2, r);
        ctx2d.strokeStyle = g;
        ctx2d.globalAlpha = alpha;
        ctx2d.lineWidth = lw;
        ctx2d.stroke();
      };

      const span = (width + height) * 0.24 + state.press * 45;
      drawArcGlow(px1, py1, span * 1.15, power * 0.55, 6.0);
      drawArcGlow(px1, py1, span * 0.85, power * 1.00, 2.0);
      drawArcGlow(px2, py2, span * 0.72, power * 0.45, 1.6);
      ctx2d.globalAlpha = 1;
    }

    function draw() {
      if (useWebGL) drawWebGL();
      else drawCanvas2D();
    }

    function frame(now) {
      raf = 0;
      if (!visible || paused) return;
      const dt = last ? Math.min(0.05, (now - last) / 1000) : 1 / 60;
      last = now;
      const target = aim();
      const spinning = s.autoAnimate;
      const steering = !!target && target.near > 0;

      if (!state.ready) {
        state.spot = restSpot();
        state.level = s.autoAnimate ? 0.82 : s.idleIntensity;
        state.ready = true;
      }

      let diff = 0;
      if (spinning && !steering) {
        state.spot = wrap(state.spot + (s.speed / TAU) * dt);
      } else {
        diff = (steering ? target.spot : restSpot()) - state.spot;
        diff -= Math.round(diff);
        state.spot = wrap(state.spot + diff * (1 - Math.exp(-dt * 8)));
      }
      const targetLevel = s.autoAnimate
        ? (0.72 + 0.28 * (target ? target.near : 0))
        : (s.idleIntensity + (1 - s.idleIntensity) * (target ? target.near : 0));
      state.level += (targetLevel - state.level) * (1 - Math.exp(-dt * 7));
      state.press *= Math.exp(-dt * 5);
      draw();

      const settling = Math.abs(diff) > 0.0002 || Math.abs(targetLevel - state.level) > 0.001 || state.press > 0.002;
      if (settling || (spinning && !steering)) raf = requestAnimationFrame(frame);
      else last = 0;
    }

    function wake() {
      if (!raf && visible && !paused) raf = requestAnimationFrame(frame);
    }

    function measure() {
      view.width = Math.max(1, button.offsetWidth);
      view.height = Math.max(1, button.offsetHeight);
      view.ratio = Math.min(window.devicePixelRatio || 1, 2);
      canvas.width = Math.max(1, Math.round((view.width + SB_PAD * 2) * view.ratio));
      canvas.height = Math.max(1, Math.round((view.height + SB_PAD * 2) * view.ratio));
      if (state.ready) draw();
      wake();
    }

    const ro = new ResizeObserver(() => measure());
    ro.observe(button);
    const io = new IntersectionObserver(entries => {
      visible = entries.some(e => e.isIntersecting);
      if (visible) { last = 0; wake(); }
    });
    io.observe(button);

    window.addEventListener('pointermove', e => {
      pointer.x = e.clientX; pointer.y = e.clientY; pointer.known = true; wake();
    }, { passive: true });
    document.documentElement.addEventListener('pointerleave', () => { pointer.known = false; wake(); });
    button.addEventListener('pointerdown', e => {
      pointer.x = e.clientX; pointer.y = e.clientY; pointer.known = true;
      if (!button.disabled) state.press = 1;
      wake();
    });

    measure();
    return {
      labelEl: label,
      mode: () => (useWebGL ? 'webgl2' : 'canvas2d'),
      setPaused(p) { paused = !!p; if (!paused) { last = 0; wake(); } },
      pulse() { state.press = 1; wake(); }
    };
  }

  /* =========================================================================
     2. LATTICE LOADER (exact React patterns, timer, blur label, done/error)
     ========================================================================= */
  const LL_PATTERNS = {
    arrow:  { 3: { cells: [1, 2, 3, 0, 1, 2, 1, 2, 3], loop: 7.2, scale: 1 } },
    dots:   { 3: { cells: [0, 1, 2, 0, 1, 2, 0, 1, 2], loop: 3, scale: 2.4 } },
    ripple: { 3: { cells: [2, 1, 2, 1, 0, 1, 2, 1, 2], loop: 4.8, scale: 1.5 } },
    spiral: { 3: { cells: [0, 1, 2, 7, 8, 3, 6, 5, 4], loop: 9, scale: 1.2, lit: 0.35 } },
    orbit:  {
      3: { cells: [0, 1, 2, 7, null, 3, 6, 5, 4], loop: 8, scale: 1.2 },
      4: { cells: [0, 1, 2, 3, 11, null, null, 4, 10, null, null, 5, 9, 8, 7, 6], loop: 6, scale: 1.2, lit: 0.45 }
    },
    snake:  {
      3: { cells: [0, 1, 2, 5, 4, 3, 6, 7, 8], loop: 9, scale: 1, lit: 0.35 },
      4: { cells: [0, 1, 2, 3, 7, 6, 5, 4, 8, 9, 10, 11, 15, 14, 13, 12], loop: 16, scale: 1, lit: 0.25 }
    },
    sweep:  { 4: { cells: [0, 1, 2, 3, 1, 2, 3, 4, 2, 3, 4, 5, 3, 4, 5, 6], loop: 5, scale: 1, lit: 0.45 } },
    spin:   { 4: { cells: [0, 0, 1, 1, 0, 0, 1, 1, 3, 3, 2, 2, 3, 3, 2, 2], loop: 4, scale: 1.6, lit: 0.35 } },
    rain:   { 4: { cells: [0, 2, 1, 3, 1, 3, 2, 4, 2, 4, 3, 5, 3, 5, 4, 6], loop: 4, scale: 1.2, lit: 0.35 } },
    pulse:  { 4: { cells: [2, 1, 1, 2, 1, 0, 0, 1, 1, 0, 0, 1, 2, 1, 1, 2], loop: 2.4, scale: 2.5, lit: 0.45 } }
  };
  const LL_DEFAULT = { 3: 'orbit', 4: 'sweep' };
  const LL_MARKS = {
    3: { done: [2, 3, 5, 7], error: [0, 2, 4, 6, 8] },
    4: { done: [7, 8, 10, 13], error: [0, 3, 5, 6, 9, 10, 12, 15] }
  };
  const fmtDs = ds => (ds < 600 ? `${(ds / 10).toFixed(1)}s` : `${Math.floor(ds / 600)}m ${((ds % 600) / 10).toFixed(1)}s`);

  function createLatticeLoader(opts = {}) {
    const n = opts.grid === 4 ? 4 : 3;
    const patName = opts.pattern || LL_DEFAULT[n];
    const pat = (LL_PATTERNS[patName] && LL_PATTERNS[patName][n]) || LL_PATTERNS[LL_DEFAULT[n]][n];
    const marks = LL_MARKS[n];
    const step = opts.step ?? 90;
    const d = step * pat.scale;
    const cycle = Math.round(pat.loop * d);

    let status = opts.status || 'working';
    let label = opts.label ?? '';
    let doneLabel = opts.doneLabel ?? 'Concluído em';
    let errorLabel = opts.errorLabel ?? 'Falhou após';
    const doneColor = opts.doneColor || '#34d399';
    const errorColor = opts.errorColor || '#f87171';
    const color = opts.color || '#c084fc';
    const glowColor = opts.glowColor || '';
    const showTimer = opts.showTimer !== false;

    const root = document.createElement('span');
    root.className = `lattice-loader${opts.className ? ` ${opts.className}` : ''}`;
    root.setAttribute('role', 'status');
    root.dataset.status = status;
    root.dataset.shape = opts.shape || 'round';
    if (opts.glow) root.setAttribute('data-glow', '');

    root.style.setProperty('--ll-n', String(n));
    root.style.setProperty('--ll-cell', `${opts.cellSize ?? 5}px`);
    root.style.setProperty('--ll-gap', `${opts.gap ?? 2}px`);
    root.style.setProperty('--ll-font', `${opts.fontSize ?? 13}px`);
    root.style.setProperty('--ll-color', color);
    root.style.setProperty('--ll-idle', String(opts.idleOpacity ?? 0.16));
    root.style.setProperty('--ll-glow', glowColor || color);
    root.style.setProperty('--ll-cycle', `${cycle}ms`);

    const gridEl = document.createElement('span');
    gridEl.className = 'lattice-loader__grid';
    gridEl.setAttribute('aria-hidden', 'true');

    const runLayer = document.createElement('span');
    runLayer.className = 'lattice-loader__layer lattice-loader__run';
    pat.cells.forEach(unit => {
      const cell = document.createElement('span');
      cell.className = 'lattice-loader__cell';
      if (unit == null) cell.setAttribute('data-hole', '');
      else {
        if (pat.lit && pat.lit !== 0.62) cell.setAttribute('data-lit', String(Math.round(pat.lit * 100)));
        cell.style.animationDelay = `${Math.round(unit * d)}ms`;
      }
      runLayer.appendChild(cell);
    });

    const markLayer = document.createElement('span');
    markLayer.className = 'lattice-loader__layer lattice-loader__mark';
    const markCells = pat.cells.map(() => {
      const cell = document.createElement('span');
      cell.className = 'lattice-loader__cell';
      markLayer.appendChild(cell);
      return cell;
    });

    gridEl.append(runLayer, markLayer);
    root.appendChild(gridEl);

    let tWork = null, tDone = null, tErr = null;
    if (opts.showLabel !== false) {
      const lblWrap = document.createElement('span');
      lblWrap.className = 'lattice-loader__label';
      tWork = document.createElement('span');
      tWork.className = 'lattice-loader__text';
      tWork.textContent = label;
      tDone = document.createElement('span');
      tDone.className = 'lattice-loader__text';
      tDone.textContent = doneLabel;
      tErr = document.createElement('span');
      tErr.className = 'lattice-loader__text';
      tErr.textContent = errorLabel;
      lblWrap.append(tWork, tDone, tErr);
      root.appendChild(lblWrap);
    }

    let timerEl = null;
    if (showTimer) {
      timerEl = document.createElement('span');
      timerEl.className = 'lattice-loader__timer';
      timerEl.textContent = '0.0s';
      root.appendChild(timerEl);
    }

    let startedAt = performance.now();
    let timerId = 0;

    function syncMarks() {
      const mKey = status === 'error' ? 'error' : 'done';
      const activeIdx = marks[mKey];
      markCells.forEach((c, i) => {
        if (activeIdx.includes(i)) c.setAttribute('data-on', '');
        else c.removeAttribute('data-on');
      });
      const mc = status === 'error' ? errorColor : doneColor;
      root.style.setProperty('--ll-mark', mc);
      root.style.setProperty('--ll-mark-glow', glowColor || mc);

      if (tWork) {
        if (status === 'working') tWork.setAttribute('data-active', ''); else tWork.removeAttribute('data-active');
        if (status === 'done') tDone.setAttribute('data-active', ''); else tDone.removeAttribute('data-active');
        if (status === 'error') tErr.setAttribute('data-active', ''); else tErr.removeAttribute('data-active');
      }
    }

    function startClock(reset = false) {
      if (!showTimer) return;
      if (reset) startedAt = performance.now();
      clearInterval(timerId);
      if (status === 'working') {
        timerEl.textContent = fmtDs(Math.floor((performance.now() - startedAt) / 100));
        timerId = setInterval(() => {
          if (!root.isConnected) { clearInterval(timerId); return; }
          timerEl.textContent = fmtDs(Math.floor((performance.now() - startedAt) / 100));
        }, 100);
      }
    }

    syncMarks();
    startClock(true);

    return {
      el: root,
      update({ status: nextStatus, label: nextLabel, doneLabel: nextDone, errorLabel: nextErr, resetTimer } = {}) {
        const prev = status;
        if (nextLabel !== undefined && tWork) { label = nextLabel; tWork.textContent = label; }
        if (nextDone !== undefined && tDone) { doneLabel = nextDone; tDone.textContent = doneLabel; }
        if (nextErr !== undefined && tErr) { errorLabel = nextErr; tErr.textContent = errorLabel; }
        if (nextStatus && nextStatus !== status) {
          status = nextStatus;
          root.dataset.status = status;
          syncMarks();
          if (status === 'working') startClock(prev !== 'working' || !!resetTimer);
          else clearInterval(timerId);
        } else if (resetTimer) {
          startClock(true);
        }
      },
      destroy() { clearInterval(timerId); }
    };
  }

  /* =========================================================================
     3. STATUS MARK (exact SVG morphing ring + check/cross + strikethrough)
     ========================================================================= */
  const SM_CHECK = 'M7.5 12.25 10.5 15.25 16.75 8.75';
  const SM_CROSS = 'M8.5 8.5 15.5 15.5M15.5 8.5 8.5 15.5';
  const SM_IDLE_DASH = 0.3;
  const SVG_NS = 'http://www.w3.org/2000/svg';

  function createStatusMark(opts = {}) {
    const size = opts.size ?? 19;
    const strokeWidth = opts.strokeWidth ?? 2;
    const dashes = Math.max(1, opts.dashes ?? 8);
    const spinDuration = opts.spinDuration ?? 1100;
    const arcLength = opts.arcLength ?? 0.68;

    const r = 10 - strokeWidth / 2;
    const C = 2 * Math.PI * r;
    const P = C / dashes;

    const root = document.createElement('span');
    root.className = `status-mark${opts.className ? ` ${opts.className}` : ''}`;
    if (opts.strike !== false) root.setAttribute('data-strike', '');
    root.style.setProperty('--sm-size', `${size}px`);
    root.style.setProperty('--sm-stroke', String(strokeWidth));
    root.style.setProperty('--sm-color', opts.color || '#c084fc');
    root.style.setProperty('--sm-done', opts.doneColor || '#34d399');
    root.style.setProperty('--sm-error', opts.errorColor || '#f87171');
    root.style.setProperty('--sm-fill', String(opts.fillOpacity ?? 0.10));
    root.style.setProperty('--sm-font', `${opts.fontSize ?? 12.5}px`);
    root.style.setProperty('--sm-draw', `${opts.drawDuration ?? 240}ms`);
    root.style.setProperty('--sm-strike-delay', `${120 + (opts.strikeDelay ?? 60)}ms`);

    const svg = document.createElementNS(SVG_NS, 'svg');
    svg.setAttribute('class', 'status-mark__glyph');
    svg.setAttribute('viewBox', '0 0 24 24');
    svg.setAttribute('width', String(size));
    svg.setAttribute('height', String(size));

    const track = document.createElementNS(SVG_NS, 'circle');
    track.setAttribute('class', 'status-mark__track');
    track.setAttribute('cx', '12'); track.setAttribute('cy', '12'); track.setAttribute('r', String(r));
    track.setAttribute('transform', 'rotate(-90 12 12)');

    const ring = document.createElementNS(SVG_NS, 'circle');
    ring.setAttribute('class', 'status-mark__ring');
    ring.setAttribute('cx', '12'); ring.setAttribute('cy', '12'); ring.setAttribute('r', String(r));
    ring.setAttribute('transform', 'rotate(-90 12 12)');

    const check = document.createElementNS(SVG_NS, 'path');
    check.setAttribute('class', 'status-mark__check');
    check.setAttribute('d', SM_CHECK);
    check.setAttribute('pathLength', '1');

    const cross = document.createElementNS(SVG_NS, 'path');
    cross.setAttribute('class', 'status-mark__cross');
    cross.setAttribute('d', SM_CROSS);
    cross.setAttribute('pathLength', '1');

    svg.append(track, ring, check, cross);
    root.appendChild(svg);

    const labelEl = document.createElement('span');
    labelEl.className = 'status-mark__label';
    const labelTxt = document.createElement('span');
    labelTxt.className = 'status-mark__text';
    labelTxt.textContent = opts.label || '';
    const strikeEl = document.createElement('span');
    strikeEl.className = 'status-mark__strike';
    strikeEl.setAttribute('aria-hidden', 'true');
    labelEl.append(labelTxt, strikeEl);
    root.appendChild(labelEl);

    const metaEl = document.createElement('span');
    metaEl.className = 'status-mark__meta';
    root.appendChild(metaEl);

    let status = opts.status || 'pending';
    let progress = opts.progress;
    let modeVal = (status === 'running' || status === 'done' || status === 'failed') ? 1 : 0;
    let targetMode = modeVal;
    let arcVal = 1;
    let targetArc = 1;
    let travelVal = 0;
    let indeterminate = false;
    let raf = 0, lastT = 0;

    function writeRing() {
      const dash = SM_IDLE_DASH * P + (arcVal * C - SM_IDLE_DASH * P) * modeVal;
      const gap = (1 - SM_IDLE_DASH) * P + ((1 - arcVal) * C - (1 - SM_IDLE_DASH) * P) * modeVal;
      ring.setAttribute('stroke-dasharray', `${Math.max(0, dash).toFixed(2)} ${Math.max(0, gap).toFixed(2)}`);
      ring.setAttribute('stroke-dashoffset', travelVal.toFixed(2));
    }

    function step(now) {
      raf = 0;
      const dt = lastT ? Math.min(0.05, (now - lastT) / 1000) : 1 / 60;
      lastT = now;

      const k = 1 - Math.exp(-dt * 14);
      modeVal += (targetMode - modeVal) * k;
      arcVal += (targetArc - arcVal) * k;

      let moving = Math.abs(targetMode - modeVal) > 0.002 || Math.abs(targetArc - arcVal) > 0.002;
      if (indeterminate) {
        travelVal -= (C / (spinDuration / 1000)) * dt;
        if (travelVal < -C) travelVal += C;
        moving = true;
      } else if (Math.abs(travelVal) > 0.05) {
        travelVal += (0 - travelVal) * k;
        moving = true;
      } else {
        travelVal = 0;
      }

      writeRing();
      if (moving && root.isConnected) raf = requestAnimationFrame(step);
      else {
        modeVal = targetMode;
        arcVal = targetArc;
        if (!indeterminate) travelVal = 0;
        writeRing();
        lastT = 0;
      }
    }

    function wake() {
      if (!raf) { lastT = 0; raf = requestAnimationFrame(step); }
    }

    function update({ status: nextStatus, progress: nextProgress, label: nextLabel, meta: nextMeta } = {}) {
      if (nextLabel !== undefined) labelTxt.textContent = nextLabel;
      if (nextMeta !== undefined) metaEl.textContent = nextMeta;
      if (nextStatus !== undefined) status = nextStatus;
      progress = nextProgress;

      const det = status === 'running' && Number.isFinite(progress);
      indeterminate = status === 'running' && !det;
      const solid = status === 'running' || status === 'done' || status === 'failed';

      root.dataset.status = status;
      if (indeterminate) root.setAttribute('data-indeterminate', '');
      else root.removeAttribute('data-indeterminate');

      const nextArc = indeterminate ? arcLength : det ? Math.max(0.06, clamp01(progress)) : 1;
      if (modeVal < 0.05 && solid) arcVal = nextArc;
      targetMode = solid ? 1 : 0;
      targetArc = nextArc;
      wake();
    }

    update({ status, progress, label: opts.label || '', meta: opts.meta || '' });
    return { el: root, update };
  }

  window.BraviceUI = {
    attachSpecularButton,
    createLatticeLoader,
    createStatusMark,
  };
})();
