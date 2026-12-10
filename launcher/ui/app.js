/* BRA VIce GPU-Accelerated Launcher App
   - Pre-decoded GPU Slide + Right-to-Left slightly lifting motion (0% flicker, 60/144 FPS)
   - Faithful Framer-Motion SquishSwitch (spring + squash & stretch + pointer drag)
   - Faithful GlideSelect (gliding highlight pill + pop-in/out + tags + checkmark)
   - Full C# WebView2 bridge for all BRA VIce backend operations */
(function () {
  const send = msg => {
    try { window.chrome?.webview?.postMessage(msg); } catch {}
  };

  let state = null;
  let currentPage = 'home'; // 'home' | 'perf' | 'gfx' | 'lib' | 'tools' | 'help'
  let lastSettingsPage = 'perf';
  let localPerf = {};
  let localGfx = {};
  let activePreset = -1;
  let iconsCache = {};
  let activeMenu = null;

  const T = (pt, en) => (state?.lang === 'en' ? en : pt);

  // ---- Tabler Icons Filled SVG Loader (inlined as currentColor!) ----
  async function loadIcon(name) {
    if (iconsCache[name]) return iconsCache[name];
    try {
      const res = await fetch(`/assets/tabler/${name}.svg`);
      let svg = await res.text();
      svg = svg.replace(/<svg([^>]*)>/, '<svg class="svg-ico"$1>');
      iconsCache[name] = svg;
      return svg;
    } catch {
      return '';
    }
  }

  async function preloadIcons(names) {
    await Promise.all(names.map(loadIcon));
  }

  function ico(name) {
    return iconsCache[name] || '';
  }

  // ---- GPU-Composited Continuous Gliding Slide Showcase (Zero Flicker!) ----
  const slideEngine = (() => {
    let urls = [];
    let idx = 0;
    let front = 'a';
    let timer = null;
    let paused = false;
    let started = false;
    const elA = document.getElementById('slide-a');
    const elB = document.getElementById('slide-b');
    const stage = document.getElementById('slide-stage');

    function decodeUrl(url) {
      return new Promise(resolve => {
        const img = new Image();
        img.src = url;
        if (img.decode) img.decode().then(resolve).catch(resolve);
        else { img.onload = resolve; img.onerror = resolve; }
      });
    }

    async function start(list) {
      if (!list || list.length === 0) return;
      if (started && urls.length === list.length && urls[0] === list[0]) return;
      urls = list.slice();
      started = true;
      idx = 0;
      await Promise.all(urls.slice(0, 3).map(decodeUrl));
      urls.slice(3).forEach(decodeUrl);

      elA.style.backgroundImage = `url("${urls[0]}")`;
      elA.className = 'slide-layer active';
      elB.className = 'slide-layer';
      front = 'a';
      schedule();
    }

    function schedule() {
      clearTimeout(timer);
      if (urls.length < 2) return;
      timer = setTimeout(() => {
        if (!paused) next();
        else schedule();
      }, 7200);
    }

    async function next() {
      const nextIdx = (idx + 1) % urls.length;
      const incoming = front === 'a' ? elB : elA;
      const outgoing = front === 'a' ? elA : elB;

      await decodeUrl(urls[nextIdx]);
      incoming.style.backgroundImage = `url("${urls[nextIdx]}")`;
      incoming.className = 'slide-layer entering';
      // Force single GPU layout commit before transition
      void incoming.offsetWidth;

      requestAnimationFrame(() => {
        incoming.classList.add('in');
        outgoing.classList.add('exiting');
      });

      setTimeout(() => {
        idx = nextIdx;
        front = front === 'a' ? 'b' : 'a';
        incoming.className = 'slide-layer active';
        outgoing.className = 'slide-layer';
        schedule();
      }, 1180);
    }

    function setPaused(p) {
      paused = !!p;
      stage.classList.toggle('paused', paused);
    }

    return { start, setPaused, next };
  })();

  // ---- COMPONENT 1: SquishSwitch (Exact spring + squash & stretch + pointer drag) ----
  function createSquishSwitch({ checked = false, label = '', disabled = false, pinkMode = false, onChange }) {
    const W = 54, H = 28, INSET = 3, THUMB = H - INSET * 2;
    const MIN = INSET, MAX = W - INSET - THUMB, MID = (MIN + MAX) * 0.5;

    const root = document.createElement('span');
    root.className = 'squish-switch-root';

    const btn = document.createElement('button');
    btn.type = 'button';
    btn.role = 'switch';
    btn.className = `squish-switch${pinkMode ? ' pink-mode' : ''}`;
    btn.setAttribute('aria-checked', String(checked));
    if (disabled) btn.setAttribute('aria-disabled', 'true');
    if (checked) btn.setAttribute('data-on', '');

    const track = document.createElement('span');
    track.className = 'squish-switch__track';
    const thumb = document.createElement('span');
    thumb.className = 'squish-switch__thumb';
    track.appendChild(thumb);
    btn.appendChild(track);
    root.appendChild(btn);

    let labelEl = null;
    if (label) {
      labelEl = document.createElement('span');
      labelEl.className = 'squish-switch__label';
      labelEl.textContent = label;
      labelEl.addEventListener('click', () => { if (!isDisabled) commit(!on); });
      root.appendChild(labelEl);
    }

    let on = !!checked;
    let isDisabled = !!disabled;
    let hover = false;
    let dragging = false;
    let dragMoved = false;
    let pressX = 0;
    let grabOffset = 0;

    let x = on ? MAX : MIN, vx = 0;
    let flow = 0, flowV = 0;
    let swell = 1, swellV = 0;
    let rafId = 0, lastT = 0;

    function applyVisual() {
      const stretch = 1 + Math.min(0.4, Math.abs(flow) / 520) * 0.48;
      const sx = stretch * swell;
      const sy = swell / stretch;
      thumb.style.transform = `translate3d(${x.toFixed(2)}px, 0, 0) scale(${sx.toFixed(4)}, ${sy.toFixed(4)})`;
    }
    applyVisual();

    function wake() {
      if (rafId) return;
      lastT = performance.now();
      rafId = requestAnimationFrame(step);
    }

    function step(now) {
      const dt = Math.min(0.032, Math.max(0.001, (now - lastT) / 1000));
      lastT = now;
      const sub = dt * 0.5;
      const targetX = on ? MAX : MIN;
      const targetSwell = hover && !isDisabled ? 1.045 : 1;

      for (let i = 0; i < 2; i++) {
        if (!dragging) {
          const ax = (170 * (targetX - x) - 21.5 * vx) / 0.9;
          vx += ax * sub;
          x += vx * sub;
        }
        const af = (320 * (vx - flow) - 40 * flowV) / 0.6;
        flowV += af * sub;
        flow += flowV * sub;

        const asw = (520 * (targetSwell - swell) - 34 * swellV) / 0.6;
        swellV += asw * sub;
        swell += swellV * sub;
      }

      applyVisual();

      const moving = dragging
        || Math.abs(targetX - x) > 0.06 || Math.abs(vx) > 0.5
        || Math.abs(flow) > 1.0 || Math.abs(flowV) > 2.0
        || Math.abs(targetSwell - swell) > 0.002 || Math.abs(swellV) > 0.01;

      if (moving) rafId = requestAnimationFrame(step);
      else {
        x = targetX; vx = 0; flow = 0; flowV = 0; swell = targetSwell; swellV = 0;
        applyVisual();
        rafId = 0;
      }
    }

    function commit(next) {
      if (next === on) return;
      on = next;
      btn.setAttribute('aria-checked', String(on));
      if (on) btn.setAttribute('data-on', '');
      else btn.removeAttribute('data-on');
      wake();
      onChange?.(on);
    }

    btn.addEventListener('pointerenter', () => { if (!isDisabled) { hover = true; wake(); } });
    btn.addEventListener('pointerleave', () => { hover = false; wake(); });
    btn.addEventListener('pointerdown', e => {
      if (isDisabled || e.button !== 0) return;
      dragging = true;
      dragMoved = false;
      pressX = e.clientX;
      const rect = track.getBoundingClientRect();
      grabOffset = (e.clientX - rect.left) - x;
      btn.setAttribute('data-held', '');
      try { btn.setPointerCapture(e.pointerId); } catch {}
      wake();
    });
    btn.addEventListener('pointermove', e => {
      if (!dragging) return;
      if (!dragMoved && Math.abs(e.clientX - pressX) > 4) dragMoved = true;
      if (!dragMoved) return;
      const rect = track.getBoundingClientRect();
      const prev = x;
      x = Math.min(MAX, Math.max(MIN, (e.clientX - rect.left) - grabOffset));
      vx = (x - prev) / 0.016;
      commit(x > MID);
    });
    const endDrag = e => {
      if (!dragging) return;
      dragging = false;
      btn.removeAttribute('data-held');
      try { btn.releasePointerCapture(e.pointerId); } catch {}
      if (!dragMoved && !isDisabled) commit(!on);
      wake();
    };
    btn.addEventListener('pointerup', endDrag);
    btn.addEventListener('pointercancel', endDrag);

    return {
      el: root,
      setChecked(val, silent = true) {
        if (val === on) return;
        on = !!val;
        btn.setAttribute('aria-checked', String(on));
        if (on) btn.setAttribute('data-on', '');
        else btn.removeAttribute('data-on');
        if (silent) { x = on ? MAX : MIN; vx = 0; applyVisual(); }
        else wake();
      },
      setDisabled(d) {
        isDisabled = !!d;
        if (isDisabled) btn.setAttribute('aria-disabled', 'true');
        else btn.removeAttribute('aria-disabled');
      },
      setLabel(txt) { if (labelEl) labelEl.textContent = txt; }
    };
  }

  // ---- COMPONENT 2: GlideSelect (Exact gliding pill + blur swap + tags + checkmark) ----
  function closeActiveMenu(instant = false) {
    if (!activeMenu) return;
    const m = activeMenu;
    activeMenu = null;
    m.close(instant);
  }

  window.addEventListener('pointerdown', e => {
    if (activeMenu && !activeMenu.contains(e.target)) closeActiveMenu(false);
  }, true);
  window.addEventListener('resize', () => closeActiveMenu(true));
  window.addEventListener('keydown', e => { if (e.key === 'Escape') closeActiveMenu(false); });

  function createGlideSelect({ options, value, disabled = false, onChange }) {
    const root = document.createElement('div');
    root.className = 'glide-select';
    if (disabled) root.setAttribute('data-disabled', '');

    let current = value;
    let isDisabled = !!disabled;

    const trigger = document.createElement('button');
    trigger.type = 'button';
    trigger.className = 'glide-select__trigger';
    trigger.disabled = isDisabled;
    trigger.setAttribute('aria-expanded', 'false');

    const labelSpan = document.createElement('span');
    labelSpan.className = 'glide-select__label';
    const chev = document.createElement('span');
    chev.className = 'glide-select__chevron';
    chev.innerHTML = '<svg width="12" height="12" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.6" stroke-linecap="round" stroke-linejoin="round"><polyline points="6 9 12 15 18 9"/></svg>';
    trigger.append(labelSpan, chev);
    root.appendChild(trigger);

    function updateLabel(animateSwap = false) {
      const found = options.find(o => o.value === current);
      labelSpan.textContent = found ? found.label : '—';
      if (animateSwap) {
        delete root.dataset.swap;
        void root.offsetWidth;
        root.dataset.swap = '';
      }
    }
    updateLabel(false);

    function openMenu() {
      closeActiveMenu(true);
      const menu = document.createElement('div');
      menu.className = 'glide-select__menu';
      menu.dataset.state = 'closed';

      const list = document.createElement('div');
      list.className = 'glide-select__list';
      const pill = document.createElement('span');
      pill.className = 'glide-select__pill';
      list.appendChild(pill);

      const selectedIdx = Math.max(0, options.findIndex(o => o.value === current));
      const STEP = 36; // 34px row + 2px gap
      let hoverIdx = selectedIdx;

      function movePill(idx, instant = false) {
        hoverIdx = idx;
        list.dataset.live = '';
        pill.style.transitionDuration = instant ? '0ms, 140ms' : '';
        pill.style.transform = `translateY(${idx * STEP}px)`;
        pill.style.opacity = '1';
      }

      options.forEach((opt, i) => {
        const row = document.createElement('div');
        row.className = 'glide-select__option';
        row.setAttribute('aria-selected', String(opt.value === current));
        row.innerHTML = `
          <span class="glide-select__name">${opt.label}</span>
          ${opt.tag ? `<span class="glide-select__tag">${opt.tag}</span>` : ''}
          <span class="glide-select__check" ${opt.value === current ? 'data-on' : ''}>
            <svg width="13" height="13" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2.8" stroke-linecap="round" stroke-linejoin="round"><polyline points="20 6 9 17 4 12"/></svg>
          </span>`;
        row.addEventListener('pointerenter', () => movePill(i, false));
        row.addEventListener('click', e => {
          e.stopPropagation();
          if (opt.value !== current) {
            current = opt.value;
            updateLabel(true);
            onChange?.(current);
          }
          closeActiveMenu(true);
        });
        list.appendChild(row);
      });

      menu.appendChild(list);
      document.body.appendChild(menu);

      // Position smartly (below or flip above if near bottom)
      const rect = trigger.getBoundingClientRect();
      const mw = Math.max(rect.width, menu.offsetWidth);
      const mh = menu.offsetHeight;
      let left = Math.min(window.innerWidth - mw - 12, Math.max(12, rect.right - mw));
      let top = rect.bottom + 6;
      if (top + mh > window.innerHeight - 12) top = Math.max(12, rect.top - mh - 6);
      menu.style.left = `${left}px`;
      menu.style.top = `${top}px`;
      menu.style.width = `${mw}px`;

      trigger.setAttribute('aria-expanded', 'true');
      void menu.offsetHeight;
      menu.dataset.state = 'open';
      movePill(selectedIdx, true);

      const handle = {
        contains: target => root.contains(target) || menu.contains(target),
        close: instant => {
          trigger.setAttribute('aria-expanded', 'false');
          if (instant) { menu.remove(); return; }
          menu.dataset.state = 'closed';
          setTimeout(() => menu.remove(), 140);
        }
      };
      activeMenu = handle;
    }

    trigger.addEventListener('click', e => {
      e.stopPropagation();
      if (isDisabled) return;
      if (trigger.getAttribute('aria-expanded') === 'true') closeActiveMenu(false);
      else openMenu();
    });

    return {
      el: root,
      setValue(v) { current = v; updateLabel(false); },
      setDisabled(d) {
        isDisabled = !!d;
        trigger.disabled = isDisabled;
        if (isDisabled) root.setAttribute('data-disabled', '');
        else root.removeAttribute('data-disabled');
      }
    };
  }

  // ---- Navigation & GlideTabBar ----
  const SETTINGS_TABS = [
    { id: 'perf', icon: 'bolt', pt: 'Desempenho', en: 'Performance' },
    { id: 'gfx', icon: 'palette', pt: 'Gráficos', en: 'Graphics' },
    { id: 'lib', icon: 'layout-grid', pt: 'Biblioteca', en: 'Library' },
    { id: 'tools', icon: 'tool', pt: 'Ferramentas', en: 'Tools' },
    { id: 'help', icon: 'help-circle', pt: 'Ajuda', en: 'Help' },
  ];

  function renderGlideTabs() {
    const bar = document.getElementById('glide-tabs');
    const pill = document.getElementById('glide-tabs-pill');
    bar.querySelectorAll('.glide-tab').forEach(n => n.remove());
    SETTINGS_TABS.forEach(t => {
      const btn = document.createElement('button');
      btn.className = `glide-tab${currentPage === t.id ? ' active' : ''}`;
      btn.dataset.page = t.id;
      btn.innerHTML = `${ico(t.icon)}<span>${T(t.pt, t.en)}</span>`;
      btn.addEventListener('click', () => setPage(t.id));
      bar.appendChild(btn);
    });
    positionTabPill(true);
  }

  function positionTabPill(instant = false) {
    const bar = document.getElementById('glide-tabs');
    const pill = document.getElementById('glide-tabs-pill');
    const active = bar.querySelector('.glide-tab.active');
    if (!active) return;
    if (instant) pill.style.transition = 'none';
    pill.style.width = `${active.offsetWidth}px`;
    pill.style.transform = `translate3d(${active.offsetLeft - 5}px, 0, 0)`;
    if (instant) { void pill.offsetWidth; pill.style.transition = ''; }
  }

  function replayAnim(el, cls) {
    el.classList.remove('anim-enter', 'slide-from-right', 'slide-from-left', 'slide-fade');
    void el.offsetWidth;
    el.classList.add(cls);
  }

  function setPage(page) {
    closeActiveMenu(true);
    const prevPage = currentPage;
    if (prevPage === 'perf' || prevPage === 'gfx') {
      send({ cmd: 'saveOptions', perf: localPerf, gfx: localGfx, notify: false });
    }
    if (prevPage === page) return;

    currentPage = page;
    const isHome = page === 'home';
    const wasHome = prevPage === 'home';
    if (!isHome) lastSettingsPage = page;

    const homeEl = document.getElementById('page-home');
    const hubEl = document.getElementById('settings-hub');
    homeEl.classList.toggle('hidden', !isHome);
    hubEl.classList.toggle('hidden', isHome);
    document.getElementById('nav-home').classList.toggle('active', isHome);
    document.getElementById('nav-settings').classList.toggle('active', !isHome);
    document.getElementById('rail-gear').classList.toggle('active', !isHome);

    if (isHome) {
      replayAnim(homeEl, 'anim-enter');
      return;
    }

    if (wasHome) {
      replayAnim(hubEl, 'anim-enter');
    }

    const prevIdx = SETTINGS_TABS.findIndex(t => t.id === prevPage);
    const nextIdx = SETTINGS_TABS.findIndex(t => t.id === page);
    const animClass = wasHome || prevIdx < 0 ? 'slide-fade' : (nextIdx > prevIdx ? 'slide-from-right' : 'slide-from-left');

    document.querySelectorAll('.subpage').forEach(sp => {
      const on = sp.id === `sub-${page}`;
      sp.classList.toggle('active', on);
      if (on) replayAnim(sp, animClass);
    });
    document.querySelectorAll('.glide-tab').forEach(tb => tb.classList.toggle('active', tb.dataset.page === page));
    requestAnimationFrame(() => positionTabPill(wasHome));
  }

  // ---- Build Performance & Graphics Lists with SquishSwitch + GlideSelect ----
  const GFX_PRESETS = [
    {
      icon: 'bolt', color: '#38bdf8', pt: 'Máximo FPS', en: 'Max FPS', ptSub: 'Prioriza fluidez na CPU', enSub: 'Prioritizes CPU fluidity',
      vals: { lodScale: '0.500000', smallCullThreshold: '3.000000', grassLod: '0.300000', treeTessellationEnabled: 'false', damageModelsEnabled: 'false', decorationResolutionShift: '2', shadowParticleShadows: 'false', shadowLongShadows: 'false', shadowAlphaTintedShadows: 'false', ssroSampleCount: '1', volumetricsRaymarchResolutionUnclamped: 'false', lensFlaresScreenResDivExponent: '3', motionBlur: 'false', waterReflectionResX: '256,128', waterReflectionSSR: 'false' }
    },
    {
      icon: 'adjustments', color: '#a855f7', pt: 'Equilibrado', en: 'Balanced', ptSub: 'Melhor balanço visual', enSub: 'Best visual balance',
      vals: { lodScale: '0.750000', smallCullThreshold: '1.500000', grassLod: '0.500000', treeTessellationEnabled: 'false', damageModelsEnabled: 'true', decorationResolutionShift: '1', shadowParticleShadows: 'false', shadowLongShadows: 'false', ssroSampleCount: '2', lensFlaresScreenResDivExponent: '2', motionBlur: 'true', waterReflectionResX: '512,256', waterReflectionSSR: 'true', anisotropicFiltering: '8' }
    },
    {
      icon: 'sparkles', color: '#e879f9', pt: 'Qualidade', en: 'Quality', ptSub: 'Detalhes e sombras altos', enSub: 'High detail & shadows',
      vals: { lodScale: '1.000000', smallCullThreshold: '1.000000', grassLod: '1.000000', treeTessellationEnabled: 'true', damageModelsEnabled: 'true', decorationResolutionShift: '0', shadowParticleShadows: 'true', shadowLongShadows: 'true', shadowAlphaTintedShadows: 'true', ssroSampleCount: '4', lensFlaresScreenResDivExponent: '1', motionBlur: 'true', waterReflectionResX: '1024,512', waterReflectionSSR: 'true', anisotropicFiltering: '16', maxTexUpgradesPerFrame: '10' }
    },
    {
      icon: 'star', color: '#34d399', pt: 'Original', en: 'Original', ptSub: 'Padrão do console', enSub: 'Console default',
      vals: { lodScale: '0.750000', smallCullThreshold: '1.500000', grassLod: '0.500000', treeTessellationEnabled: 'false', damageModelsEnabled: 'true', decorationResolutionShift: '1', shadowParticleShadows: 'false', shadowLongShadows: 'false', shadowAlphaTintedShadows: 'false', ssroSampleCount: '2', volumetricsRaymarchResolutionUnclamped: 'false', lensFlaresScreenResDivExponent: '2', motionBlur: 'true', anisotropicFiltering: '0', sharpenEnabled: 'true', sharpenIntensity: '1.000000', manualMipBias: '-1.500000', waterReflectionResX: '512,256', waterReflectionSSR: 'true', maxTexUpgradesPerFrame: '5' }
    }
  ];

  function addSection(container, text) {
    const el = document.createElement('div');
    el.className = 'section-label';
    el.textContent = text;
    container.appendChild(el);
  }

  function addSelectRow(container, { title, desc, options, value, disabled = false, onChange }) {
    const row = document.createElement('div');
    row.className = `setting-row${disabled ? ' disabled' : ''}`;
    row.innerHTML = `<div class="setting-info"><div class="setting-name">${title}</div>${desc ? `<div class="setting-desc">${desc}</div>` : ''}</div>`;
    const gs = createGlideSelect({ options, value, disabled, onChange });
    row.appendChild(gs.el);
    container.appendChild(row);
    return { row, control: gs };
  }

  function addSwitchRow(container, { title, desc, checked, disabled = false, onChange }) {
    const row = document.createElement('div');
    row.className = `setting-row${disabled ? ' disabled' : ''}`;
    row.innerHTML = `<div class="setting-info"><div class="setting-name">${title}</div>${desc ? `<div class="setting-desc">${desc}</div>` : ''}</div>`;
    const sw = createSquishSwitch({ checked, disabled, onChange });
    row.appendChild(sw.el);
    container.appendChild(row);
    return { row, control: sw };
  }

  function renderPerfList() {
    const c = document.getElementById('perf-list');
    c.innerHTML = '';
    const nv = state.gpu.dlssPossible;
    let resCtrl = null;

    addSection(c, T('IMAGEM · O QUE MAIS MUDA O FPS', 'PICTURE · WHAT CHANGES FPS THE MOST'));
    addSelectRow(c, {
      title: 'Console',
      desc: T('Series S é mais leve (8 GB VRAM); Series X exige 12 GB+.', 'Series S is lighter (8 GB VRAM); Series X needs 12 GB+.'),
      value: localPerf.console,
      options: [
        { value: 'series-s', label: 'Xbox Series S', tag: T('recomendado · 8 GB', 'recommended · 8 GB') },
        { value: 'series-x', label: 'Xbox Series X', tag: T('mais pesado · 12 GB+', 'heavier · 12 GB+') },
      ],
      onChange: v => {
        localPerf.console = v;
        if (v === 'series-s') {
          if (localPerf.res !== 'series-s-1080') localPerf.xRes = localPerf.res;
          localPerf.res = 'series-s-1080';
        } else {
          localPerf.res = localPerf.xRes || '1440';
        }
        if (resCtrl) {
          resCtrl.control.setValue(localPerf.res);
          resCtrl.control.setDisabled(v === 'series-s');
          resCtrl.row.classList.toggle('disabled', v === 'series-s');
        }
      }
    });

    resCtrl = addSelectRow(c, {
      title: T('Resolução', 'Resolution'),
      desc: T('Resolução interna do console (no Series S fica fixa em 1080p).', 'Console render resolution (locked to 1080p on Series S).'),
      value: localPerf.res,
      disabled: localPerf.console === 'series-s',
      options: [
        { value: '1440', label: T('1440p nativo', '1440p native') },
        { value: '1080to1440', label: '1080p → 1440p' },
        { value: '4k', label: '4K', tag: '3840 × 2160' },
        { value: 'series-s-1080', label: '1080p', tag: T('padrão Series S', 'Series S default') },
      ],
      onChange: v => { localPerf.res = v; if (v !== 'series-s-1080') localPerf.xRes = v; }
    });

    addSelectRow(c, {
      title: nv ? 'NVIDIA DLSS' : 'AMD FSR 4 / 3.1',
      desc: T('Upscaling inteligente de imagem e economia de VRAM.', 'Smart image upscaling and VRAM savings.'),
      value: localPerf.dlss,
      options: [
        { value: 'dlaa', label: 'DLAA', tag: T('melhor imagem', 'best picture') },
        { value: 'quality', label: T('Qualidade', 'Quality') },
        { value: 'balanced', label: T('Equilibrado', 'Balanced') },
        { value: 'performance', label: T('Desempenho', 'Performance'), tag: T('recomendado · menos VRAM', 'recommended · less VRAM') },
        { value: 'off', label: T('Desligado', 'Off'), tag: T('upscaler do jogo', "game's upscaler") },
      ],
      onChange: v => { localPerf.dlss = v; }
    });

    addSelectRow(c, {
      title: T('Geração de quadros', 'Frame generation'),
      desc: T('Multiplica a fluidez visual na tela (2x recomendado).', 'Multiplies visual fluidity on screen (2x recommended).'),
      value: localPerf.fg,
      options: [
        { value: '0', label: T('Desligada', 'Off'), tag: T('menos VRAM', 'less VRAM') },
        { value: '2', label: '2x', tag: T('recomendado · ~1,5 GB', 'recommended · ~1.5 GB') },
        { value: '3', label: '3x', tag: 'RTX 50' },
        { value: '4', label: '4x', tag: 'RTX 50' },
      ],
      onChange: v => { localPerf.fg = v; }
    });

    addSelectRow(c, {
      title: T('Tipo de geração', 'Frame generation type'),
      desc: T('Motor usado pela geração de quadros.', 'Engine used for frame generation.'),
      value: localPerf.fgType,
      disabled: !nv,
      options: [
        { value: 'auto', label: T('Automático', 'Automatic') },
        { value: 'dlss', label: 'NVIDIA DLSS' },
        { value: 'fsr', label: 'AMD FSR 3', tag: T('só 2x', '2x only') },
      ],
      onChange: v => { localPerf.fgType = v; }
    });

    addSelectRow(c, {
      title: T('Limite de FPS', 'FPS cap'),
      desc: T('Trava de quadros por segundo.', 'Frames per second limit.'),
      value: localPerf.fps,
      options: [
        { value: '1000', label: T('Sem limite', 'No cap'), tag: T('recomendado', 'recommended') },
        { value: '60', label: '60 FPS' },
        { value: '30', label: '30 FPS', tag: T('original do jogo', "game's own") },
      ],
      onChange: v => { localPerf.fps = v; }
    });

    addSection(c, T('TEXTURAS E MEMÓRIA', 'TEXTURES AND MEMORY'));
    addSelectRow(c, {
      title: T('Texturas', 'Textures'),
      desc: T('Em placas de 8 GB use Média para evitar crash por falta de VRAM.', 'On 8 GB cards use Medium to avoid out-of-VRAM crashes.'),
      value: localPerf.tex,
      options: [
        { value: 'high', label: T('Alta', 'High'), tag: '10 GB+ VRAM' },
        { value: 'medium', label: T('Média', 'Medium'), tag: T('recomendado 8 GB', 'recommended 8 GB') },
        { value: 'low', label: T('Baixa', 'Low'), tag: T('não recomendado', 'not recommended') },
      ],
      onChange: v => { localPerf.tex = v; }
    });

    addSection(c, T('CORREÇÕES E CONTROLES', 'FIXES AND CONTROLS'));
    addSwitchRow(c, {
      title: T('Corrigir rostos', 'Fix faces'),
      desc: T('Mantém rostos no lugar certo (um pouco mais pesado na CPU).', 'Keeps faces in place (slightly heavier on CPU).'),
      checked: localPerf.faces === 'on',
      onChange: on => { localPerf.faces = on ? 'on' : 'off'; }
    });
    addSwitchRow(c, {
      title: T('Luz da água', 'Water light'),
      desc: T('Recomendado ligado; desligue só se aparecerem blocos pretos.', 'Recommended on; disable only if black blocks appear.'),
      checked: localPerf.water === 'on',
      onChange: on => { localPerf.water = on ? 'on' : 'off'; }
    });
    addSwitchRow(c, {
      title: T('Teclado e mouse', 'Keyboard and mouse'),
      desc: T('Habilita jogar com teclado e mouse além do controle.', 'Enables playing with keyboard & mouse in addition to controller.'),
      checked: localPerf.mnk === 'on',
      onChange: on => { localPerf.mnk = on ? 'on' : 'off'; }
    });
    addSelectRow(c, {
      title: T('Preparar shaders', 'Prepare shaders'),
      desc: T('Quando compilar shaders antes de abrir o jogo.', 'When to pre-compile shaders before launch.'),
      value: localPerf.preload,
      options: [
        { value: 'auto', label: T('Automático', 'Automatic'), tag: T('só na 1ª vez', 'first time only') },
        { value: 'always', label: T('Sempre antes de abrir', 'Always before opening') },
        { value: 'never', label: T('Nunca', 'Never') },
      ],
      onChange: v => { localPerf.preload = v; }
    });
    addSwitchRow(c, {
      title: T('Versão de diagnóstico', 'Diagnostics build'),
      desc: T('Desligado: release (mais rápida). Ligado: diag, mais lenta, grava logs e capturas para análise. Volta para release sempre que o launcher abre.', 'Off: release (faster). On: diag, slower, writes logs and captures for analysis. Back to release whenever the launcher opens.'),
      checked: localPerf.build === 'diag',
      onChange: on => { localPerf.build = on ? 'diag' : 'release'; send({ cmd: 'setBuild', build: localPerf.build }); }
    });

    const tip = document.createElement('div');
    tip.className = 'perf-tip';
    tip.textContent = nv
      ? T('As opções valem no próximo JOGAR (que salva automaticamente). O gargalo principal é o processador; baixar a resolução reduz VRAM mas altera pouco o FPS.', 'Options apply on next PLAY (auto-saved). The main bottleneck is the CPU; lowering resolution reduces VRAM with modest FPS gain.')
      : T(`${state.gpu.name}: upscale via AMD FSR 4 / 3.1 e geração de quadros FSR 3 (2x).`, `${state.gpu.name}: upscaling via AMD FSR 4 / 3.1 and FSR 3 frame generation (2x).`);
    c.appendChild(tip);
  }

  function renderGfxSection() {
    const presetsEl = document.getElementById('gfx-presets');
    presetsEl.innerHTML = '';
    GFX_PRESETS.forEach((p, idx) => {
      const tile = document.createElement('button');
      tile.className = `action-tile${activePreset === idx ? ' active' : ''}`;
      tile.innerHTML = `
        <div class="tile-badge" style="background:${p.color}26;color:${p.color}">${ico(p.icon)}</div>
        <div><div class="tile-title">${T(p.pt, p.en)}</div><div class="tile-sub">${T(p.ptSub, p.enSub)}</div></div>`;
      tile.addEventListener('click', () => {
        if (!state.gfx.available) return;
        activePreset = idx;
        Object.assign(localGfx, p.vals);
        renderGfxSection();
        showToast(T('Predefinição aplicada. Clique em Salvar para gravar.', 'Preset applied. Click Save to write settings.'));
      });
      presetsEl.appendChild(tile);
    });

    const c = document.getElementById('gfx-list');
    c.innerHTML = '';
    const dis = !state.gfx.available;
    const orig = T('original', 'original'), rec = T('recomendado', 'recommended'), max = T('máximo FPS', 'max FPS'), heavy = T('mais pesado', 'heavier'), light = T('mais leve', 'lighter');

    const sel = (key, title, opts) => addSelectRow(c, {
      title, value: localGfx[key], disabled: dis || localGfx[key] === undefined, options: opts,
      onChange: v => { localGfx[key] = v; activePreset = -1; }
    });
    const sw = (key, title, desc) => addSwitchRow(c, {
      title, desc, checked: localGfx[key] === 'true', disabled: dis || localGfx[key] === undefined,
      onChange: on => { localGfx[key] = on ? 'true' : 'false'; activePreset = -1; }
    });

    addSection(c, T('DISTÂNCIA E DETALHE · O QUE MAIS PESA NA CPU', 'DISTANCE AND DETAIL · HEAVIEST ON CPU'));
    sel('lodScale', T('Distância de detalhe', 'Level of detail distance'), [
      { value: '0.500000', label: '0,50', tag: max }, { value: '0.600000', label: '0,60' },
      { value: '0.750000', label: '0,75', tag: rec }, { value: '0.850000', label: '0,85' },
      { value: '1.000000', label: '1,00', tag: heavy }, { value: '1.250000', label: '1,25', tag: heavy }
    ]);
    sel('smallCullThreshold', T('Corte de objetos pequenos', 'Small object culling'), [
      { value: '1.000000', label: '1,0', tag: heavy }, { value: '1.500000', label: '1,5', tag: rec },
      { value: '2.000000', label: '2,0' }, { value: '3.000000', label: '3,0', tag: max }
    ]);
    sel('grassLod', T('Grama', 'Grass'), [
      { value: '0.300000', label: '0,3', tag: max }, { value: '0.500000', label: '0,5', tag: rec },
      { value: '0.800000', label: '0,8', tag: heavy }, { value: '1.000000', label: '1,0' }
    ]);
    sw('treeTessellationEnabled', T('Árvores com tesselação', 'Tree tessellation'), T('Desligado (original) · Ligado é mais pesado', 'Off (original) · On is heavier'));
    sw('damageModelsEnabled', T('Danos nos veículos', 'Vehicle damage'), T('Ligado (original) · Desligado é mais leve', 'On (original) · Off is lighter'));
    sel('decorationResolutionShift', T('Resolução de decalques', 'Decal resolution'), [
      { value: '0', label: T('Alta', 'High') }, { value: '1', label: T('Média', 'Medium'), tag: orig }, { value: '2', label: T('Baixa', 'Low'), tag: light }
    ]);

    addSection(c, T('SOMBRAS E EFEITOS', 'SHADOWS AND EFFECTS'));
    sw('shadowParticleShadows', T('Sombras de partículas', 'Particle shadows'), T('Desligado recomendado · Ligado pesa na GPU/CPU', 'Off recommended · On is heavier'));
    sw('shadowLongShadows', T('Sombras longas', 'Long shadows'), T('Desligado (original) · Ligado é mais pesado', 'Off (original) · On is heavier'));
    sw('shadowAlphaTintedShadows', T('Sombras de vidro colorido', 'Tinted glass shadows'), orig);
    sel('ssroSampleCount', T('Oclusão de ambiente (amostras)', 'Ambient occlusion (samples)'), [
      { value: '1', label: '1', tag: light }, { value: '2', label: '2', tag: orig }, { value: '4', label: '4', tag: heavy }
    ]);
    sw('volumetricsRaymarchResolutionUnclamped', T('Volumetria sem limite', 'Unclamped volumetrics'), T('Desligado (original) · Ligado é mais pesado', 'Off (original) · On is heavier'));
    sel('lensFlaresScreenResDivExponent', T('Reflexos de lente', 'Lens flares'), [
      { value: '1', label: T('Resolução cheia', 'Full resolution') }, { value: '2', label: T('Metade', 'Half'), tag: orig }, { value: '3', label: T('Um quarto', 'Quarter'), tag: light }
    ]);
    sw('motionBlur', T('Desfoque de movimento', 'Motion blur'), T('Ligado (original)', 'On (original)'));

    addSection(c, T('IMAGEM', 'PICTURE'));
    sel('anisotropicFiltering', T('Filtro anisotrópico', 'Anisotropic filtering'), [
      { value: '0', label: T('Desligado', 'Off'), tag: orig }, { value: '2', label: '2x' }, { value: '4', label: '4x' }, { value: '8', label: '8x' }, { value: '16', label: '16x' }
    ]);
    sw('sharpenEnabled', T('Nitidez', 'Sharpening'), T('Ligada (original)', 'On (original)'));
    sel('sharpenIntensity', T('Intensidade da nitidez', 'Sharpening strength'), [
      { value: '0.500000', label: '0,5' }, { value: '1.000000', label: '1,0', tag: orig }, { value: '1.500000', label: '1,5' }
    ]);
    sel('manualMipBias', T('Viés de mipmap das texturas', 'Texture mip bias'), [
      { value: '-1.500000', label: '-1,5', tag: T('original · nítido', 'original · sharper') },
      { value: '-1.000000', label: '-1,0' }, { value: '-0.500000', label: '-0,5' }, { value: '0.000000', label: '0', tag: light }
    ]);

    addSection(c, T('ÁGUA E TEXTURAS', 'WATER AND TEXTURES'));
    sel('waterReflectionResX', T('Reflexo na água', 'Water reflection'), [
      { value: '256,128', label: '256 × 128', tag: light }, { value: '512,256', label: '512 × 256', tag: orig }, { value: '1024,512', label: '1024 × 512', tag: heavy }
    ]);
    sw('waterReflectionSSR', T('Reflexo da água na tela', 'Screen-space water reflection'), T('Ligado (original)', 'On (original)'));
    sel('maxTexUpgradesPerFrame', T('Texturas melhoradas por frame', 'Texture upgrades per frame'), [
      { value: '5', label: '5', tag: orig }, { value: '10', label: '10', tag: T('usa mais VRAM', 'uses more VRAM') }, { value: '20', label: '20', tag: T('só com folga de VRAM', 'spare VRAM only') }
    ]);
  }

  // ---- Library, Tools, Help ----
  function renderLibrary() {
    const grid = document.getElementById('lib-grid');
    const q = document.getElementById('lib-search').value.trim().toLowerCase();
    grid.innerHTML = '';
    const filtered = (state.games || []).filter(g => !q || g.name.toLowerCase().includes(q));
    filtered.forEach(g => {
      const card = document.createElement('div');
      card.className = `game-card${g.id === state.selectedId ? ' active' : ''}`;
      card.innerHTML = `
        <div class="game-cover">${g.coverUrl ? `<img src="${g.coverUrl}" alt="" />` : g.initials}</div>
        <div class="game-name">${g.favorite ? '★ ' : ''}${g.name}</div>
        <div class="game-meta">${g.launchCount}×${g.lastPlayed ? ` · ${g.lastPlayed}` : ''}</div>`;
      card.addEventListener('click', () => send({ cmd: 'selectGame', id: g.id }));
      card.addEventListener('dblclick', () => { send({ cmd: 'selectGame', id: g.id }); setPage('home'); });
      grid.appendChild(card);
    });
  }

  function renderTools() {
    document.getElementById('tools-info').textContent =
      `GPU: ${state.gpu.name} (${state.gpu.vendor.toUpperCase()})\nPort: ${state.portRoot}\nPipelines: ${state.pipelinesFolder}`;

    const defs = [
      { id: 'portFolder', icon: 'folder', color: '#a855f7', pt: 'Pasta do port', en: 'Port folder', ptS: 'Alterar o diretório raiz do BRA VIce', enS: 'Change the BRA VIce root folder' },
      { id: 'gameExe', icon: 'device-gamepad-2', color: '#e879f9', pt: 'Executável do jogo', en: 'Game executable', ptS: 'Apontar para game_scarlett_master.exe', enS: 'Locate game_scarlett_master.exe' },
      { id: 'pipelinesFolder', icon: 'database', color: '#38bdf8', pt: 'Pasta dos pipelines', en: 'Pipelines folder', ptS: 'Reutilizar cache de shaders entre versões', enS: 'Reuse shader cache across versions' },
      { id: 'backgroundsFolder', icon: 'photo', color: '#a855f7', pt: 'Imagens de fundo', en: 'Background images', ptS: 'Abrir pasta local de artes personalizadas', enS: 'Open local custom artwork folder' },
      { id: 'dlss', icon: 'download', color: '#34d399', pt: 'Baixar NVIDIA DLSS', en: 'Get NVIDIA DLSS', ptS: 'Instalar DLLs oficiais do DLSS / Streamline', enS: 'Install official DLSS / Streamline DLLs' },
      { id: 'fsr', icon: 'download', color: '#38bdf8', pt: 'Baixar AMD FSR', en: 'Get AMD FSR', ptS: 'Instalar bibliotecas AMD FSR 3 / 4', enS: 'Install AMD FSR 3 / 4 libraries' },
      { id: 'logs', icon: 'file-text', color: '#38bdf8', pt: 'Abrir logs', en: 'Open logs', ptS: 'Ver relatórios de execução e diagnóstico', enS: 'Inspect runtime and crash logs' },
      { id: 'sendLog', icon: 'brand-github', color: '#e879f9', pt: 'Enviar log para o GitHub', en: 'Send log to GitHub', ptS: 'Nos ajude a fazer um port melhor enviando a última log', enS: 'Help us improve the port by submitting your latest log' },
      { id: 'saves', icon: 'device-floppy', color: '#a855f7', pt: 'Abrir saves', en: 'Open saves', ptS: 'Fazer backup dos seus arquivos de save', enS: 'Back up your game save files' },
      { id: 'reloadBg', icon: 'sparkles', color: '#e879f9', pt: 'Próxima arte de fundo', en: 'Next backdrop art', ptS: 'Avançar o slide de fundo imediatamente', enS: 'Advance background slide now' },
      { id: 'setupAgain', icon: 'wand', color: '#34d399', pt: 'Configurar de novo', en: 'Set up again', ptS: 'Executar assistente inicial passo a passo', enS: 'Run first-time setup wizard again' },
    ];
    const grid = document.getElementById('tools-grid');
    grid.innerHTML = '';
    defs.forEach(d => {
      const tile = document.createElement('button');
      tile.className = 'action-tile';
      tile.innerHTML = `
        <div class="tile-badge" style="background:${d.color}24;color:${d.color}">${ico(d.icon)}</div>
        <div><div class="tile-title">${T(d.pt, d.en)}</div><div class="tile-sub">${T(d.ptS, d.enS)}</div></div>`;
      tile.addEventListener('click', () => send({ cmd: 'tool', id: d.id }));
      grid.appendChild(tile);
    });
  }

  function renderHelp() {
    document.getElementById('help-guide').textContent = T(
      'Na primeira vez, o BRA VIce pede a pasta do port e depois o game_scarlett_master.exe.\n\n' +
      '• Início: escolha Series X ou S, ative o Mod Menu se quiser e clique em JOGAR. Um clique basta: o runtime e os shaders são preparados automaticamente só quando necessário.\n\n' +
      '• Desempenho: ajuste console, resolução, DLSS/FSR, geração de quadros, limite de FPS, texturas, correções de rostos/água, teclado e mouse, e pré-compilação de shaders.\n\n' +
      '• Gráficos: controle as opções internas do jogo com predefinições prontas (Máximo FPS, Equilibrado, Qualidade e Original). O arquivo original fica salvo em backup.\n\n' +
      '• Atalhos no jogo: F1 abre opções, F3 mostra contador de FPS, F11 abre o Mod Menu (se ativado). Enquanto o jogo roda, o lançador pausa todas as animações para consumir 0% de GPU/CPU.\n\n' +
      'Problemas? Abra a pasta de logs ao lado e envie o arquivo mais recente.',
      'On first launch, BRA VIce asks for the port folder and game_scarlett_master.exe.\n\n' +
      '• Home: pick Series X or S, toggle Mod Menu if desired, and click PLAY. One click is enough: runtime and shaders are prepared automatically only when needed.\n\n' +
      '• Performance: tune console profile, resolution, DLSS/FSR, frame generation, FPS cap, textures, face/water fixes, keyboard & mouse, and shader pre-compilation.\n\n' +
      '• Graphics: edit the game\'s own settings with presets (Max FPS, Balanced, Quality, Original). The original file is safely backed up.\n\n' +
      '• In-game shortcuts: F1 opens settings, F3 shows FPS counter, F11 opens Mod Menu (if enabled). While playing, the launcher pauses all animations to use 0% GPU/CPU.\n\n' +
      'Issues? Open the logs folder on the right and share the newest log file.'
    );

    const links = document.getElementById('help-links');
    links.innerHTML = '';
    [
      { icon: 'sparkles', color: '#e879f9', pt: 'Enviar log de diagnóstico', en: 'Send diagnostic log', ptS: 'Nos ajude a fazer um port melhor em 1 clique', enS: 'Help us improve the port in 1 click', fn: () => send({ cmd: 'openSendLog' }) },
      { icon: 'file-text', color: '#38bdf8', pt: 'Abrir pasta de logs', en: 'Open logs folder', ptS: 'Envie o log mais recente ao reportar bugs', enS: 'Share the newest log when reporting issues', fn: () => send({ cmd: 'tool', id: 'logs' }) },
      { icon: 'brand-github', color: '#a855f7', pt: 'Projeto no GitHub', en: 'Project on GitHub', ptS: 'Acompanhe atualizações e código-fonte', enS: 'Follow updates and source code', fn: () => send({ cmd: 'openUrl', url: state.projectUrl }) },
    ].forEach(item => {
      const tile = document.createElement('button');
      tile.className = 'action-tile';
      tile.innerHTML = `
        <div class="tile-badge" style="background:${item.color}24;color:${item.color}">${ico(item.icon)}</div>
        <div><div class="tile-title">${T(item.pt, item.en)}</div><div class="tile-sub">${T(item.ptS, item.enS)}</div></div>`;
      tile.addEventListener('click', item.fn);
      links.appendChild(tile);
    });
  }

  // ---- Home Mod Menu SquishSwitch + Specular Play Button + Shader Pipeline HUD ----
  let homeModSwitch = null;
  let playSpecular = null;
  let playInlineLoader = null;
  let updateInlineLoader = null;
  let hudLoader = null;
  let hudMarks = null;
  let hudLastStepIdx = 0;

  function ensurePlaySpecular() {
    if (playSpecular || !window.BraviceUI) return;
    const playBtn = document.getElementById('btn-play');
    playSpecular = window.BraviceUI.attachSpecularButton(playBtn, {
      radius: 14,
      lineColor: '#fdf4ff',
      baseColor: '#c084fc',
      intensity: 1.28,
      idleIntensity: 0.55,
      shineSize: 14,
      shineFade: 38,
      thickness: 1.55,
      glow: 1.18,
      speed: 0.44,
      followMouse: true,
      proximity: 260,
      autoAnimate: true,
    });
  }

  function ensureShaderHud() {
    if (hudLoader || !window.BraviceUI) return;
    hudLoader = window.BraviceUI.createLatticeLoader({
      grid: 4,
      pattern: 'sweep',
      shape: 'round',
      color: '#c084fc',
      doneColor: '#34d399',
      errorColor: '#f87171',
      cellSize: 4.5,
      gap: 2,
      fontSize: 13,
      glow: true,
      showTimer: true,
      label: T('Preparando shaders', 'Preparing shaders'),
      doneLabel: T('Concluído em', 'Done in'),
      errorLabel: T('Falhou após', 'Failed after'),
    });
    document.getElementById('hud-loader-slot').appendChild(hudLoader.el);

    const stepsEl = document.getElementById('hud-steps');
    hudMarks = [0, 1, 2].map(() => {
      const m = window.BraviceUI.createStatusMark({
        status: 'pending',
        color: '#c084fc',
        doneColor: '#34d399',
        errorColor: '#f87171',
        size: 18,
        strokeWidth: 2,
        fontSize: 12.2,
        strike: true,
      });
      stepsEl.appendChild(m.el);
      return m;
    });
  }

  function renderShaderHud(st) {
    ensureShaderHud();
    const cbox = document.getElementById('console-box');
    const cout = document.getElementById('console-output');
    const stepsEl = document.getElementById('hud-steps');
    const pillEl = document.getElementById('hud-step-pill');
    const progRow = document.getElementById('hud-progress-row');
    const progFill = document.getElementById('hud-progress-fill');
    const pctEl = document.getElementById('hud-pct');

    const visible = !!st.consoleVisible;
    cbox.classList.toggle('hidden', !visible);
    document.getElementById('btn-console-close').classList.toggle('hidden', !st.consoleError);
    cout.classList.toggle('error', !!st.consoleError);
    if (!visible) {
      hudLastStepIdx = 0;
      return;
    }

    cout.textContent = st.consoleText || '';
    cout.scrollTop = cout.scrollHeight;

    const prep = st.prep;
    const isErr = !!st.consoleError;
    const isExec = st.playStage === 'executing';
    const isPrep = st.playStage === 'preparing' || !!prep;
    const showSteps = isPrep || isExec || (isErr && hudLastStepIdx >= 0);

    stepsEl.classList.toggle('hidden', !showSteps);
    progRow.classList.toggle('hidden', !showSteps);

    const stepDefs = [
      T('1/3 · Traduzir shaders do cache', '1/3 · Translate cached shaders'),
      T('2/3 · Compilar pipelines gráficos', '2/3 · Build graphics pipelines'),
      T('3/3 · Montar biblioteca de cache', '3/3 · Assemble pipeline library'),
    ];

    let activeIdx = hudLastStepIdx;
    let stepProg = null;
    let activeMeta = '';
    if (prep?.step === 'shaders') {
      activeIdx = 0;
      stepProg = prep.total > 0 ? prep.progress : null;
      activeMeta = prep.made > 0 ? `${prep.made.toLocaleString()} shaders` : '';
    } else if (prep?.step === 'pipelines') {
      activeIdx = 1;
      stepProg = prep.total > 0 ? prep.progress : null;
      activeMeta = prep.total > 0 ? `${prep.made.toLocaleString()}/${prep.total.toLocaleString()}` : '';
    } else if (prep?.step === 'library') {
      activeIdx = 2;
      stepProg = prep.progress;
      activeMeta = `${Math.round((prep.progress || 0) * 100)}%`;
    } else if (isExec) {
      activeIdx = 3; // all 3 shader steps done!
    }
    if (!isErr) hudLastStepIdx = activeIdx;

    if (hudLoader) {
      hudLoader.update({
        status: isErr ? 'error' : (activeIdx >= 3 && !isExec) ? 'done' : 'working',
        label: isExec
          ? T('Iniciando GTA VI…', 'Launching GTA VI…')
          : prep?.step === 'pipelines'
            ? T('Compilando pipelines', 'Building pipelines')
            : prep?.step === 'library'
              ? T('Finalizando biblioteca', 'Finalizing library')
              : T('Preparando shaders', 'Preparing shaders'),
        doneLabel: T('Concluído em', 'Done in'),
        errorLabel: T('Falhou após', 'Failed after'),
      });
    }

    pillEl.classList.remove('hidden', 'done', 'error');
    if (isErr) {
      pillEl.textContent = T('Erro', 'Error');
      pillEl.classList.add('error');
    } else if (activeIdx >= 3) {
      pillEl.textContent = T('3/3 Prontos', '3/3 Ready');
      pillEl.classList.add('done');
    } else {
      pillEl.textContent = T(`Etapa ${activeIdx + 1}/3`, `Step ${activeIdx + 1}/3`);
    }

    if (hudMarks && showSteps) {
      hudMarks.forEach((mark, i) => {
        if (i < activeIdx) {
          mark.update({ status: 'done', label: stepDefs[i], meta: T('OK', 'OK') });
        } else if (i === activeIdx) {
          if (isErr) mark.update({ status: 'failed', label: stepDefs[i], meta: T('Erro', 'Error') });
          else mark.update({ status: 'running', progress: stepProg, label: stepDefs[i], meta: activeMeta });
        } else {
          mark.update({ status: 'pending', label: stepDefs[i], meta: '' });
        }
      });

      const overall = activeIdx >= 3
        ? 1
        : (activeIdx + (Number.isFinite(stepProg) ? stepProg : 0.25)) / 3;
      const pct = Math.round(Math.max(0, Math.min(1, overall)) * 100);
      progFill.style.width = `${pct}%`;
      pctEl.textContent = `${pct}%`;
    }
  }

  // ---- Full UI Render from C# State ----
  let lastLang = '';
  let lastPerfGfxSig = '';

  function renderAll() {
    if (!state) return;
    const game = (state.games || []).find(g => g.id === state.selectedId) || (state.games || [])[0] || null;
    const matport = game?.isMatport === true;

    // Start GPU Slide engine with all 7 wallpapers
    if (state.slides?.length) slideEngine.start(state.slides);

    // Top bar & sidebar icons
    document.getElementById('nav-home').innerHTML = `${ico('home')}<span>${T('Início', 'Home')}</span>`;
    document.getElementById('nav-settings').innerHTML = ico('settings');
    document.getElementById('rail-gear').innerHTML = ico('settings');
    document.getElementById('lang-pt').classList.toggle('active', state.lang !== 'en');
    document.getElementById('lang-en').classList.toggle('active', state.lang === 'en');

    // Left rail games
    const rail = document.getElementById('rail-games');
    rail.innerHTML = '';
    (state.games || []).slice(0, 9).forEach(g => {
      const btn = document.createElement('button');
      btn.className = `rail-item${g.id === state.selectedId ? ' active' : ''}`;
      btn.title = g.name;
      if (g.coverUrl) btn.innerHTML = `<img src="${g.coverUrl}" alt="${g.name}" />`;
      else if (g.isMatport) btn.innerHTML = `<img src="/assets/gta6-vi.png" alt="GTA VI" />`;
      else btn.textContent = g.initials;
      btn.addEventListener('click', () => { send({ cmd: 'selectGame', id: g.id }); setPage('home'); });
      rail.appendChild(btn);
    });
    const addRail = document.createElement('button');
    addRail.className = 'rail-item';
    addRail.title = T('Adicionar jogo', 'Add game');
    addRail.innerHTML = ico('plus');
    addRail.addEventListener('click', () => send({ cmd: 'addGame' }));
    rail.appendChild(addRail);

    // Hero Identity
    document.getElementById('hero-logo').classList.toggle('hidden', !matport);
    document.getElementById('hero-title-fallback').classList.toggle('hidden', matport);
    document.getElementById('hero-title-fallback').textContent = game ? game.name : 'BRA VIce';
    document.getElementById('hero-xbox').classList.toggle('hidden', !matport);
    document.getElementById('hero-platform').textContent = matport ? T('Xbox Series no PC', 'Xbox Series on PC') : (game ? game.name : T('Bem-vindo ao BRA VIce', 'Welcome to BRA VIce'));

    if (matport) {
      const up = state.gpu.dlssPossible ? 'DLSS' : 'FSR';
      const dlss = game.dlssMode === 'off' ? T(`${up} desligado`, `${up} off`) : `${up} ${game.dlssMode}`;
      const fg = game.frameGeneration ? `Frame Gen ${state.gpu.dlssPossible ? game.frameGenerationMultiplier : 2}x` : T('Sem Frame Gen', 'No Frame Gen');
      document.getElementById('hero-subtitle').textContent = `${state.gpu.name}  ·  ${dlss}  ·  ${fg}`;
      document.getElementById('hero-summary').textContent =
        state.gameRunning ? T('O jogo está rodando. O lançador pausa animações para não consumir recursos.', 'Game is running. The launcher pauses animations to save resources.') :
        state.playStage === 'preparing' ? T('Preparando shaders e arquivos antes de abrir o jogo…', 'Preparing shaders and files before launching…') :
        state.playStage === 'executing' ? T('Iniciando o jogo — a janela abrirá em instantes.', 'Starting the game — its window will appear shortly.') :
        T('Tudo configurado. Clique em JOGAR — na primeira vez os shaders são preparados automaticamente.', 'Ready to play. Click PLAY — on first launch shaders prepare automatically.');
    } else {
      document.getElementById('hero-subtitle').textContent = game ? T('Jogo de PC', 'PC game') : T('Selecione a pasta do port e o executável do jogo.', 'Pick the port folder and game executable.');
      document.getElementById('hero-summary').textContent = '';
    }

    // Quick Setup Card
    document.getElementById('setup-card').classList.toggle('hidden', !matport);
    document.getElementById('setup-heading').textContent = T('CONFIGURAÇÃO RÁPIDA', 'QUICK SETUP');
    document.getElementById('profile-hint').textContent = T('Series X: maior qualidade (12 GB+)  ·  Series S: mais leve (8 GB)', 'Series X: higher quality (12 GB+)  ·  Series S: lighter (8 GB)');
    const isS = game?.consoleProfile === 'series-s';
    document.getElementById('btn-series-x').classList.toggle('active', !isS);
    document.getElementById('btn-series-s').classList.toggle('active', isS);

    const modLabel = T('Ativar Mod Menu no jogo (tecla F11)', 'Enable in-game Mod Menu (F11 key)');
    if (!homeModSwitch) {
      homeModSwitch = createSquishSwitch({
        checked: !!game?.modMenu,
        label: modLabel,
        pinkMode: true,
        onChange: on => send({ cmd: 'setModMenu', on })
      });
      document.getElementById('mod-menu-slot').appendChild(homeModSwitch.el);
    } else {
      homeModSwitch.setChecked(!!game?.modMenu, true);
      homeModSwitch.setLabel(modLabel);
    }

    // Play & Tune buttons (preserve SpecularButton WebGL2/Canvas2D overlay inside #btn-play!)
    ensurePlaySpecular();
    const playBtn = document.getElementById('btn-play');
    const playLabel = playBtn.querySelector('.specular-button__label') || playBtn;
    const playBusy = state.playStage === 'preparing' || state.playStage === 'executing';
    const playText = state.playStage === 'preparing' ? T('PREPARANDO…', 'PREPARING…') :
      state.playStage === 'executing' ? T('EXECUTANDO…', 'STARTING…') :
      state.playStage === 'playing' ? T('JOGANDO', 'PLAYING') : T('JOGAR', 'PLAY');
    if (playBusy && window.BraviceUI) {
      if (!playInlineLoader) {
        playInlineLoader = window.BraviceUI.createLatticeLoader({
          grid: 3, pattern: 'orbit', cellSize: 4, gap: 1.5, color: '#ffffff', glow: true,
          showTimer: false, showLabel: false,
        });
      }
      playLabel.replaceChildren(playInlineLoader.el, Object.assign(document.createElement('span'), { textContent: playText }));
    } else {
      playLabel.innerHTML = `${ico('player-play')}<span>${playText}</span>`;
    }
    playBtn.disabled = !!state.update || !(state.playStage === 'idle' || state.playStage === 'preparing');
    playBtn.classList.toggle('hidden', !game);

    const tuneBtn = document.getElementById('btn-tune');
    tuneBtn.innerHTML = `${ico('adjustments')}<span>${T('Ajustar FPS e Gráficos', 'Tune FPS & Graphics')}</span>`;
    tuneBtn.classList.toggle('hidden', !matport);

    // Shader Preparation HUD (LatticeLoader + 3-Step StatusMark Checklist + Progress + Console)
    renderShaderHud(state);

    // Right Column Card 1: System Status
    document.getElementById('status-heading').textContent = T('STATUS DO SISTEMA', 'SYSTEM STATUS');
    document.getElementById('sk-0').textContent = T('Placa de vídeo', 'Graphics card');
    document.getElementById('sk-1').textContent = 'Runtime';
    document.getElementById('sk-2').textContent = 'Shaders';
    document.getElementById('sk-3').textContent = T('Versão', 'Version');

    document.getElementById('sv-0').textContent = state.gpu.shortName;
    const sv1 = document.getElementById('sv-1');
    sv1.textContent = !state.hasRoot ? T('PASTA?', 'FOLDER?') : state.hasRuntime ? T('PRONTO', 'READY') : T('NO 1º JOGO', 'ON FIRST PLAY');
    sv1.classList.toggle('ok', state.hasRuntime);

    const sv2 = document.getElementById('sv-2');
    const prepBar = document.getElementById('prep-bar');
    if (state.prep) {
      sv2.textContent = state.prep.label;
      sv2.classList.remove('ok');
      prepBar.classList.remove('hidden');
      document.getElementById('prep-fill').style.width = `${Math.round(state.prep.progress * 100)}%`;
    } else {
      sv2.textContent = state.hasShaders ? T('PREPARADOS', 'PREPARED') : T('NO 1º JOGO', 'ON FIRST PLAY');
      sv2.classList.toggle('ok', state.hasShaders);
      prepBar.classList.add('hidden');
    }

    const sv3 = document.getElementById('sv-3');
    const updBar = document.getElementById('upd-bar');
    if (state.update) {
      sv3.textContent = state.update.text;
      sv3.classList.remove('ok');
      updBar.classList.remove('hidden');
      document.getElementById('upd-fill').style.width = `${Math.round(state.update.done * 100)}%`;
    } else {
      sv3.textContent = state.version;
      sv3.classList.toggle('ok', state.gameRunning);
      updBar.classList.add('hidden');
    }

    // Right Column Card 2: Project & Shortcuts
    document.getElementById('project-heading').textContent = T('PROJETO & ATALHOS', 'PROJECT & SHORTCUTS');
    document.getElementById('project-note').textContent = T('Atualize o port em 1 clique ou acesse o GitHub.', 'Update the port in 1 click or visit GitHub.');
    const updBtn = document.getElementById('btn-update');
    if (state.update && window.BraviceUI) {
      if (!updateInlineLoader) {
        updateInlineLoader = window.BraviceUI.createLatticeLoader({
          grid: 3, pattern: 'pulse', cellSize: 3.5, gap: 1.5, color: '#38bdf8', glow: true,
          showTimer: false, showLabel: false,
        });
      }
      updBtn.replaceChildren(updateInlineLoader.el, Object.assign(document.createElement('span'), { textContent: `${Math.round(state.update.done * 100)}%` }));
      updBtn.disabled = true;
    } else {
      updBtn.innerHTML = `${ico('download')}<span>${T('Atualizar', 'Update')}</span>`;
      updBtn.disabled = false;
    }
    document.getElementById('btn-github').innerHTML = `${ico('brand-github')}<span>GitHub</span>`;
    document.getElementById('keys-block').classList.toggle('hidden', !matport);
    document.getElementById('keys-heading').textContent = T('ATALHOS NO JOGO', 'IN-GAME SHORTCUTS');
    document.getElementById('keys-list').innerHTML = `
      <div class="key-row"><span class="key-badge">F1</span><span class="key-sep">·</span><span>${T('Menu de configurações', 'Settings menu')}</span></div>
      <div class="key-row"><span class="key-badge">F3</span><span class="key-sep">·</span><span>${T('Contador de FPS', 'FPS counter')}</span></div>
      <div class="key-row"><span class="key-badge">F11</span><span class="key-sep">·</span><span>${T('Mod Menu (se ativado)', 'Mod Menu (if enabled)')}</span></div>`;

    // Right Column Card 3: Pix Support (Home & Help)
    if (state.pixQr) {
      document.getElementById('pix-qr').src = state.pixQr;
      document.getElementById('help-pix-qr').src = state.pixQr;
    }
    const pixTitle = T('Ajude o projeto', 'Support the project');
    const pixNote = T('Escaneie o QR Code ou copie o código Pix abaixo.', 'Scan the QR code or copy the Pix code below.');
    const pixBtnHtml = `${ico('copy')}<span>${T('Copiar Pix', 'Copy Pix')}</span>`;
    document.getElementById('pix-title').textContent = pixTitle;
    document.getElementById('pix-note').textContent = pixNote;
    document.getElementById('btn-pix-copy').innerHTML = pixBtnHtml;
    document.getElementById('help-pix-title').textContent = pixTitle;
    document.getElementById('help-pix-note').textContent = pixNote;
    document.getElementById('btn-help-pix-copy').innerHTML = pixBtnHtml;

    // Settings Hub headings & buttons
    document.getElementById('perf-title').textContent = T('Desempenho', 'Performance');
    document.getElementById('perf-note').textContent = T('Opções do port: imagem, texturas, correções e controles. JOGAR salva antes de abrir.', 'Port options: picture, textures, fixes and controls. PLAY saves before opening.');
    document.getElementById('btn-warm').innerHTML = `${ico('flame')}<span>${T('Compilar shaders', 'Compile shaders')}</span>`;
    document.getElementById('btn-perf-save').innerHTML = `${ico('device-floppy')}<span>${T('Salvar', 'Save')}</span>`;

    document.getElementById('gfx-title').textContent = T('Gráficos do jogo', 'Game graphics');
    document.getElementById('gfx-note').textContent = state.gfx.available
      ? `${T('Arquivo: ', 'File: ')}${state.gfx.filePath}`
      : T('O arquivo de opções aparece após a primeira vez que o jogo abre.', 'The game options file appears after the game runs once.');
    document.getElementById('btn-gfx-save').innerHTML = `${ico('device-floppy')}<span>${T('Salvar', 'Save')}</span>`;

    document.getElementById('lib-title').textContent = T('Sua biblioteca', 'Your library');
    document.getElementById('lib-note').textContent = T('Gerencie seus jogos, capas e favoritos. Clique duas vezes para selecionar.', 'Manage your games, covers and favorites. Double-click to select.');
    document.getElementById('lib-search').placeholder = T('Buscar jogos...', 'Search games...');
    const hasSel = !!game;
    const favBtn = document.getElementById('btn-lib-fav');
    document.getElementById('btn-lib-edit').innerHTML = `${ico('pencil')}<span>${T('Editar', 'Edit')}</span>`;
    document.getElementById('btn-lib-edit').disabled = !hasSel;
    favBtn.innerHTML = `${ico('star')}<span>${game?.favorite ? T('Favorito', 'Favourite') : T('Favoritar', 'Favourite')}</span>`;
    favBtn.disabled = !hasSel;
    favBtn.classList.toggle('fav-on', !!game?.favorite);
    document.getElementById('btn-lib-del').innerHTML = `${ico('trash')}<span>${T('Remover', 'Remove')}</span>`;
    document.getElementById('btn-lib-del').disabled = !hasSel;
    document.getElementById('btn-lib-add').innerHTML = `${ico('circle-plus')}<span>${T('Adicionar jogo', 'Add game')}</span>`;

    document.getElementById('tools-title').textContent = T('Ferramentas', 'Tools');
    document.getElementById('tools-sub').textContent = T('Caminhos do port, cache de pipelines, DLSS/FSR, logs e saves.', 'Port paths, pipeline cache, DLSS/FSR, logs and saves.');
    document.getElementById('help-title').textContent = T('Ajuda & Guia Rápido', 'Help & Quick Guide');
    document.getElementById('help-sub').textContent = T('Tudo o que você precisa para rodar GTA VI no PC com estabilidade.', 'Everything you need to run GTA VI on PC smoothly.');

    // Rebuild tabs & option lists when language or saved options change
    const sig = JSON.stringify({ l: state.lang, p: state.perf, g: state.gfx });
    if (lastLang !== state.lang) {
      lastLang = state.lang;
      renderGlideTabs();
      renderTools();
      renderHelp();
    }
    if (sig !== lastPerfGfxSig) {
      lastPerfGfxSig = sig;
      localPerf = { ...state.perf };
      localGfx = { ...(state.gfx?.values || {}) };
      renderPerfList();
      renderGfxSection();
    }
    renderLibrary();
    if (activeModal?.kind === 'setup') refreshSetupModal();
  }

  // ---- Custom Liquid Glass Modals (Setup Wizard, Alerts, Confirmations) ----
  let activeModal = null;

  function closeModal() {
    const ov = document.getElementById('modal-overlay');
    if (!activeModal) return;
    activeModal = null;
    ov.classList.remove('open');
    ov.classList.add('closing');
    setTimeout(() => {
      if (!activeModal) {
        ov.classList.add('hidden');
        ov.classList.remove('closing');
        ov.setAttribute('aria-hidden', 'true');
      }
    }, 230);
  }

  function showModalDom(wide = false) {
    const ov = document.getElementById('modal-overlay');
    const card = document.getElementById('modal-card');
    card.classList.toggle('wide', !!wide);
    ov.classList.remove('hidden', 'closing');
    ov.setAttribute('aria-hidden', 'false');
    void ov.offsetWidth;
    ov.classList.add('open');
  }

  function refreshSetupModal() {
    if (!activeModal || activeModal.kind !== 'setup') return;
    const portOk = !!state?.portRootValid;
    const exeOk = !!state?.gameExeValid;
    const portPath = portOk ? state.portRoot : T('Selecione a pasta extraída do BRA VIce', 'Select the extracted BRA VIce folder');
    const exePath = exeOk ? state.gameExePath : T('Selecione game_scarlett_master.exe', 'Select game_scarlett_master.exe');

    activeModal.mark1?.update({
      status: portOk ? 'done' : 'running',
      progress: portOk ? 1 : undefined,
      label: T('1. Pasta do Port (BRA VIce)', '1. Port Folder (BRA VIce)'),
      meta: portOk ? T('OK', 'OK') : T('Pendente', 'Pending'),
    });
    activeModal.mark2?.update({
      status: exeOk ? 'done' : (portOk ? 'running' : 'pending'),
      progress: exeOk ? 1 : undefined,
      label: T('2. Executável do Jogo (game_scarlett_master.exe)', '2. Game Executable (game_scarlett_master.exe)'),
      meta: exeOk ? T('OK', 'OK') : T('Pendente', 'Pending'),
    });

    if (activeModal.card1) activeModal.card1.classList.toggle('done', portOk);
    if (activeModal.card2) activeModal.card2.classList.toggle('done', exeOk);
    if (activeModal.path1) activeModal.path1.textContent = portPath;
    if (activeModal.path2) activeModal.path2.textContent = exePath;
    if (activeModal.doneBtn) {
      activeModal.doneBtn.textContent = (portOk && exeOk) ? T('Concluir configuração', 'Finish setup') : T('Fechar por enquanto', 'Close for now');
    }
  }

  function openModal(cfg) {
    closeActiveMenu(true);
    const card = document.getElementById('modal-card');
    card.innerHTML = '';

    if (cfg.kind === 'setup') {
      activeModal = { kind: 'setup' };
      card.innerHTML = `
        <div class="modal-head">
          <div class="modal-icon"><img src="/assets/gta6-vi.png" alt="VI" /></div>
          <div class="modal-head-text">
            <div class="modal-kicker">${T('CONFIGURAÇÃO INICIAL', 'FIRST-TIME SETUP')}</div>
            <div class="modal-title">${T('Bem-vindo ao BRA VIce', 'Welcome to BRA VIce')}</div>
          </div>
          <button class="modal-x" id="m-close" aria-label="Fechar">✕</button>
        </div>
        <div class="modal-body">${T(
          'Antes de jogar pela primeira vez, aponte onde está a pasta extraída do port e o executável principal do GTA VI.',
          'Before your first launch, point to the extracted port folder and the main GTA VI executable.'
        )}</div>
        <div class="modal-steps">
          <div class="setup-step-card" id="m-step1">
            <div class="setup-step-info">
              <div id="m-mark1"></div>
              <div class="setup-step-path" id="m-path1"></div>
            </div>
            <button class="glass-btn setup-step-btn" id="m-btn1">${ico('folder')}<span>${T('Selecionar pasta', 'Select folder')}</span></button>
          </div>
          <div class="setup-step-card" id="m-step2">
            <div class="setup-step-info">
              <div id="m-mark2"></div>
              <div class="setup-step-path" id="m-path2"></div>
            </div>
            <button class="glass-btn setup-step-btn" id="m-btn2">${ico('device-gamepad-2')}<span>${T('Localizar .exe', 'Locate .exe')}</span></button>
          </div>
        </div>
        <div class="modal-actions">
          <button class="modal-btn-primary" id="m-done"></button>
        </div>`;

      activeModal.card1 = card.querySelector('#m-step1');
      activeModal.card2 = card.querySelector('#m-step2');
      activeModal.path1 = card.querySelector('#m-path1');
      activeModal.path2 = card.querySelector('#m-path2');
      activeModal.doneBtn = card.querySelector('#m-done');
      activeModal.mark1 = window.BraviceUI.createStatusMark({ status: 'running', size: 19, fontSize: 13, strike: true });
      activeModal.mark2 = window.BraviceUI.createStatusMark({ status: 'pending', size: 19, fontSize: 13, strike: true });
      card.querySelector('#m-mark1').appendChild(activeModal.mark1.el);
      card.querySelector('#m-mark2').appendChild(activeModal.mark2.el);

      card.querySelector('#m-btn1').addEventListener('click', () => send({ cmd: 'pickPortFolder' }));
      card.querySelector('#m-btn2').addEventListener('click', () => send({ cmd: 'pickGameExe' }));
      card.querySelector('#m-close').addEventListener('click', closeModal);
      card.querySelector('#m-done').addEventListener('click', closeModal);
      refreshSetupModal();
      showModalDom(true);
      return;
    }

    if (cfg.kind === 'sendLog') {
      activeModal = { kind: 'sendLog', crashed: !!cfg.crashed, sending: false };
      const errChip = cfg.crashed
        ? `<span class="log-meta-chip err">${T('Erro detectado', 'Error detected')}</span>`
        : `<span class="log-meta-chip">${T('Sessão encerrada', 'Session ended')}</span>`;

      card.innerHTML = `
        <div class="modal-head">
          <div class="modal-icon ${cfg.crashed ? 'warning' : 'cyan'}">${ico('file-text')}</div>
          <div class="modal-head-text">
            <div class="modal-kicker">BRA VICE · ${T('DIAGNÓSTICO', 'DIAGNOSTICS')}</div>
            <div class="modal-title">${T('Deseja enviar essa Log?', 'Send this log?')}</div>
          </div>
          <button class="modal-x" id="m-close" aria-label="Fechar">✕</button>
        </div>
        <div class="modal-body">${T(
          'Nos ajude a fazer um port melhor — envie sua log de execução para analisarmos desempenho, estabilidade e correções.',
          'Help us make a better port — share your runtime log so we can analyze performance, stability, and fixes.'
        )}</div>
        <div class="log-modal-field">
          <label class="log-modal-label" for="m-log-desc">${T('Descreva o que aconteceu.', 'Describe what happened.')}</label>
          <textarea id="m-log-desc" class="log-modal-textarea" placeholder="${T('Opcional: ex. fechou ao dirigir rápido, queda de FPS em tal área, bug visual…', 'Optional: e.g. crashed while driving fast, FPS drop in area, visual glitch…')}"></textarea>
        </div>
        <div class="log-meta-strip">
          ${errChip}
          <span>${cfg.version || 'v3.7.1'}</span>
          <span>·</span>
          <span>${cfg.profile || 'Series S'}</span>
          <span>·</span>
          <span>${cfg.logFileName || 'bravice.log'}</span>
        </div>
        <div class="log-privacy-note">${cfg.relayConfigured
          ? T('Envio automático em 1 clique (sem precisar de conta no GitHub). Seu nome de usuário é removido automaticamente.', '1-click automatic upload (no GitHub account needed). Your Windows username is stripped automatically.')
          : T('Seu nome de usuário é removido automaticamente antes do envio para o GitHub.', 'Your Windows username is stripped automatically before posting to GitHub.')}</div>
        <div id="m-log-status" class="log-send-status hidden"></div>
        <div id="m-log-error" class="log-error-box hidden"></div>
        <div class="modal-actions">
          <button class="glass-btn modal-btn-secondary" id="m-ok-fine">${T('Tudo ok', 'All good')}</button>
          <button class="modal-btn-primary" id="m-send-log">${T('Enviar', 'Send')}</button>
        </div>`;

      const descEl = card.querySelector('#m-log-desc');
      const statusBox = card.querySelector('#m-log-status');
      const errorBox = card.querySelector('#m-log-error');
      const sendBtn = card.querySelector('#m-send-log');
      const okBtn = card.querySelector('#m-ok-fine');
      let safetyTimer = null;

      activeModal.onLogResult = res => {
        clearTimeout(safetyTimer);
        activeModal.sending = false;
        if (res.ok) {
          errorBox.classList.add('hidden');
          activeModal.loader?.update({
            status: 'done',
            doneLabel: res.mode === 'browser'
              ? T('Aberto no navegador em', 'Opened in browser in')
              : res.action === 'commented'
                ? T('Anexado à issue existente em', 'Added to existing issue in')
                : T('Log enviada com sucesso em', 'Log sent in'),
          });
          if (res.issueUrl && res.mode === 'relay') {
            const linkBtn = document.createElement('button');
            linkBtn.className = 'log-issue-link';
            linkBtn.textContent = res.issueNumber ? `Issue #${res.issueNumber}` : T('Ver issue', 'View issue');
            linkBtn.addEventListener('click', () => send({ cmd: 'openUrl', url: res.issueUrl }));
            statusBox.appendChild(linkBtn);
          }
          sendBtn.classList.add('hidden');
          okBtn.textContent = T('Fechar', 'Close');
          okBtn.disabled = false;
          showToast(res.mode === 'browser'
            ? T('Issue pré-preenchida aberta no navegador (log completa copiada no Ctrl+V)!', 'Pre-filled issue opened in browser (full log copied to clipboard)!')
            : T('Obrigado! Sua log foi enviada para o GitHub.', 'Thank you! Your log was submitted to GitHub.'));
        } else {
          activeModal.loader?.update({ status: 'error', errorLabel: T('Falha ao enviar', 'Failed to send') });
          errorBox.innerHTML = `<span>${res.error || T('Não foi possível enviar a log.', 'Could not send log.')}</span>`;
          const fbBtn = document.createElement('button');
          fbBtn.className = 'log-fallback-btn';
          fbBtn.textContent = T('Abrir no navegador', 'Open in browser');
          fbBtn.addEventListener('click', () => {
            send({ cmd: 'sendLog', description: descEl.value.trim(), crashed: !!cfg.crashed, forceBrowser: true });
          });
          errorBox.appendChild(fbBtn);
          errorBox.classList.remove('hidden');
          sendBtn.disabled = false;
          okBtn.disabled = false;
          sendBtn.textContent = T('Tentar novamente', 'Retry');
        }
      };

      sendBtn.addEventListener('click', () => {
        if (activeModal.sending) return;
        activeModal.sending = true;
        sendBtn.disabled = true;
        okBtn.disabled = true;
        errorBox.classList.add('hidden');
        statusBox.innerHTML = '';
        statusBox.classList.remove('hidden');
        activeModal.loader = window.BraviceUI.createLatticeLoader({
          grid: 3, pattern: 'orbit', color: '#c084fc', doneColor: '#34d399', errorColor: '#f87171',
          cellSize: 4.5, gap: 2, fontSize: 13, glow: true, showTimer: true,
          label: T('Enviando log sanitizada…', 'Sending sanitized log…'),
        });
        statusBox.appendChild(activeModal.loader.el);
        send({ cmd: 'sendLog', description: descEl.value.trim(), crashed: !!cfg.crashed });
        clearTimeout(safetyTimer);
        safetyTimer = setTimeout(() => {
          if (activeModal?.sending) {
            activeModal.onLogResult?.({ ok: false, error: T('Tempo esgotado aguardando envio da log completa.', 'Timed out while uploading full log.') });
          }
        }, 180000);
      });

      activeModal.onLogProgress = txt => {
        if (activeModal?.sending && txt) {
          activeModal.loader?.update({ label: txt });
        }
      };

      card.querySelector('#m-close').addEventListener('click', closeModal);
      okBtn.addEventListener('click', closeModal);
      showModalDom(false);
      setTimeout(() => descEl.focus(), 180);
      return;
    }

    // Standard Liquid Glass Alert or Confirm Modal
    activeModal = { kind: cfg.kind || 'alert' };
    const tone = cfg.tone || 'info';
    const iconName = tone === 'danger' ? 'trash' : tone === 'warning' ? 'flame' : tone === 'success' ? 'sparkles' : 'help-circle';
    const isConfirm = cfg.kind === 'confirm';
    card.innerHTML = `
      <div class="modal-head">
        <div class="modal-icon ${tone}">${ico(iconName)}</div>
        <div class="modal-head-text">
          <div class="modal-kicker">BRA VICE</div>
          <div class="modal-title">${cfg.title || 'BRA VIce'}</div>
        </div>
        <button class="modal-x" id="m-close" aria-label="Fechar">✕</button>
      </div>
      <div class="modal-body">${cfg.message || ''}</div>
      <div class="modal-actions">
        ${isConfirm ? `<button class="glass-btn modal-btn-secondary" id="m-cancel">${T('Cancelar', 'Cancel')}</button>` : ''}
        <button class="modal-btn-primary${tone === 'danger' ? ' danger' : ''}" id="m-confirm">${cfg.confirmText || 'OK'}</button>
      </div>`;

    card.querySelector('#m-close').addEventListener('click', closeModal);
    card.querySelector('#m-cancel')?.addEventListener('click', closeModal);
    card.querySelector('#m-confirm').addEventListener('click', () => {
      if (isConfirm && cfg.confirmCmd) send({ cmd: cfg.confirmCmd });
      closeModal();
    });
    showModalDom(false);
  }

  // ---- Toast ----
  let toastTimer = null;
  function showToast(msg) {
    const el = document.getElementById('toast');
    el.textContent = msg;
    el.classList.remove('hidden');
    clearTimeout(toastTimer);
    toastTimer = setTimeout(() => el.classList.add('hidden'), 2600);
  }

  window.addEventListener('keydown', e => {
    if (e.key === 'Escape' && activeModal) closeModal();
  });
  document.getElementById('modal-overlay').addEventListener('click', e => {
    if (e.target === e.currentTarget) closeModal();
  });

  // ---- Static Event Wiring ----
  document.getElementById('nav-home').addEventListener('click', () => setPage('home'));
  document.getElementById('nav-settings').addEventListener('click', () => setPage(currentPage === 'home' ? lastSettingsPage : 'home'));
  document.getElementById('rail-gear').addEventListener('click', () => setPage(currentPage === 'home' ? lastSettingsPage : 'home'));
  document.getElementById('lang-pt').addEventListener('click', () => send({ cmd: 'setLang', lang: 'pt-BR' }));
  document.getElementById('lang-en').addEventListener('click', () => send({ cmd: 'setLang', lang: 'en' }));
  document.getElementById('btn-series-x').addEventListener('click', () => send({ cmd: 'setConsole', profile: 'series-x' }));
  document.getElementById('btn-series-s').addEventListener('click', () => send({ cmd: 'setConsole', profile: 'series-s' }));
  document.getElementById('btn-play').addEventListener('click', () => send({ cmd: 'play' }));
  document.getElementById('btn-tune').addEventListener('click', () => setPage('perf'));
  document.getElementById('btn-console-close').addEventListener('click', () => send({ cmd: 'closeConsole' }));
  document.getElementById('btn-update').addEventListener('click', () => send({ cmd: 'updatePort' }));
  document.getElementById('btn-github').addEventListener('click', () => state && send({ cmd: 'openUrl', url: state.projectUrl }));

  function wirePixCopy(btnId) {
    document.getElementById(btnId).addEventListener('click', () => {
      send({ cmd: 'copyPix' });
      const b = document.getElementById(btnId);
      b.innerHTML = `${ico('copy')}<span>${T('Copiado!', 'Copied!')}</span>`;
      showToast(T('Código Pix copiado para a área de transferência!', 'Pix code copied to clipboard!'));
      setTimeout(() => { b.innerHTML = `${ico('copy')}<span>${T('Copiar Pix', 'Copy Pix')}</span>`; }, 2000);
    });
  }
  wirePixCopy('btn-pix-copy');
  wirePixCopy('btn-help-pix-copy');

  document.getElementById('btn-warm').addEventListener('click', () => send({ cmd: 'warmShaders' }));
  document.getElementById('btn-perf-save').addEventListener('click', () => send({ cmd: 'saveOptions', perf: localPerf, gfx: localGfx, notify: true }));
  document.getElementById('btn-gfx-save').addEventListener('click', () => send({ cmd: 'saveOptions', perf: localPerf, gfx: localGfx, notify: true }));
  document.getElementById('lib-search').addEventListener('input', () => renderLibrary());
  document.getElementById('btn-lib-add').addEventListener('click', () => send({ cmd: 'addGame' }));
  document.getElementById('btn-lib-edit').addEventListener('click', () => send({ cmd: 'editGame' }));
  document.getElementById('btn-lib-fav').addEventListener('click', () => send({ cmd: 'toggleFavorite' }));
  document.getElementById('btn-lib-del').addEventListener('click', () => send({ cmd: 'removeGame' }));

  window.addEventListener('resize', () => {
    if (currentPage !== 'home') positionTabPill(true);
  });

  // ---- Receive Messages from C# ----
  window.chrome?.webview?.addEventListener('message', e => {
    const msg = typeof e.data === 'string' ? JSON.parse(e.data) : e.data;
    if (!msg) return;
    if (msg.type === 'state') {
      state = msg;
      renderAll();
    } else if (msg.type === 'pause') {
      window.__setAuroraPaused?.(msg.paused);
      slideEngine.setPaused(msg.paused);
      playSpecular?.setPaused(msg.paused);
    } else if (msg.type === 'reloadBg') {
      slideEngine.next();
    } else if (msg.type === 'toast') {
      showToast(msg.message);
    } else if (msg.type === 'openModal') {
      openModal(msg);
    } else if (msg.type === 'logProgress') {
      activeModal?.onLogProgress?.(msg.label);
    } else if (msg.type === 'logResult') {
      activeModal?.onLogResult?.(msg);
    }
  });

  // ---- Bootstrap ----
  window.addEventListener('DOMContentLoaded', async () => {
    await preloadIcons([
      'home', 'settings', 'bolt', 'palette', 'layout-grid', 'tool', 'help-circle',
      'player-play', 'adjustments', 'download', 'brand-github', 'copy', 'plus',
      'flame', 'device-floppy', 'sparkles', 'star', 'circle-plus', 'pencil',
      'trash', 'folder', 'device-gamepad-2', 'database', 'photo', 'file-text', 'wand'
    ]);
    send({ cmd: 'ready' });
  });
})();
