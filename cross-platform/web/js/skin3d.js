import * as THREE from 'three';
import { loadImage } from './util.js';

const TEX = 64;

function addFace(pos, nor, uv, idx, verts, normal, rect) {
  // rect = [u, v, w, h] in skin pixels, v measured from top
  const [u, v, w, h] = rect;
  const base = pos.length / 3;
  for (const p of verts) pos.push(p[0], p[1], p[2]);
  for (let i = 0; i < 4; i++) nor.push(normal[0], normal[1], normal[2]);
  // vertex order: BL, BR, TR, TL
  uv.push(u / TEX, (v + h) / TEX, (u + w) / TEX, (v + h) / TEX, (u + w) / TEX, v / TEX, u / TEX, v / TEX);
  idx.push(base, base + 1, base + 2, base, base + 2, base + 3);
}

/**
 * 生成一个 Minecraft 皮肤盒体；UV 区域按官方 64x64 展开图：
 * 顺序为 [右侧(-X), 正面(+Z), 左侧(+X), 背面(-Z), 顶面(+Y), 底面(-Y)]。
 */
function buildBoxGeometry(texW, texH, texD, sizeW, sizeH, sizeD, u, v) {
  const hw = sizeW / 2, hh = sizeH / 2, hd = sizeD / 2;
  const pos = [], nor = [], uv = [], idx = [];
  const R = {
    top: [u + texD, v, texW, texD],
    bottom: [u + texD, v + texD + texH, texW, texD],
    right: [u, v + texD, texD, texH],              // 角色右侧 = -X
    front: [u + texD, v + texD, texW, texH],        // +Z
    left: [u + texD + texW, v + texD, texD, texH],  // 角色左侧 = +X
    back: [u + texD + texW + texD, v + texD, texW, texH], // -Z
  };
  // +X (角色左侧)
  addFace(pos, nor, uv, idx, [[hw,-hh,hd],[hw,-hh,-hd],[hw,hh,-hd],[hw,hh,hd]], [1,0,0], R.left);
  // -X (角色右侧)
  addFace(pos, nor, uv, idx, [[-hw,-hh,-hd],[-hw,-hh,hd],[-hw,hh,hd],[-hw,hh,-hd]], [-1,0,0], R.right);
  // +Y 顶面（屏幕上方为 -Z）
  addFace(pos, nor, uv, idx, [[-hw,hh,hd],[hw,hh,hd],[hw,hh,-hd],[-hw,hh,-hd]], [0,1,0], R.top);
  // -Y 底面（屏幕上方为 +Z）
  addFace(pos, nor, uv, idx, [[-hw,-hh,-hd],[hw,-hh,-hd],[hw,-hh,hd],[-hw,-hh,hd]], [0,-1,0], R.bottom);
  // +Z 正面
  addFace(pos, nor, uv, idx, [[-hw,-hh,hd],[hw,-hh,hd],[hw,hh,hd],[-hw,hh,hd]], [0,0,1], R.front);
  // -Z 背面
  addFace(pos, nor, uv, idx, [[hw,-hh,-hd],[-hw,-hh,-hd],[-hw,hh,-hd],[hw,hh,-hd]], [0,0,-1], R.back);
  const geo = new THREE.BufferGeometry();
  geo.setAttribute('position', new THREE.Float32BufferAttribute(pos, 3));
  geo.setAttribute('normal', new THREE.Float32BufferAttribute(nor, 3));
  geo.setAttribute('uv', new THREE.Float32BufferAttribute(uv, 2));
  geo.setIndex(idx);
  return geo;
}

export async function createSkinViewer(canvas, callbacks = {}) {
  const renderer = new THREE.WebGLRenderer({ canvas, antialias: true, alpha: true, preserveDrawingBuffer: true });
  renderer.setPixelRatio(Math.min(window.devicePixelRatio || 1, 2));
  renderer.outputColorSpace = THREE.SRGBColorSpace;
  renderer.toneMapping = THREE.NoToneMapping;
  renderer.setClearColor(0x000000, 0);

  const scene = new THREE.Scene();
  const camera = new THREE.PerspectiveCamera(31, 1, 0.1, 400);
  let camDist = 78;
  camera.position.set(0, 17.2, camDist);
  camera.lookAt(0, 16.2, 0);

  scene.add(new THREE.HemisphereLight(0xd6e8ff, 0x18233c, 2.0));
  const key = new THREE.DirectionalLight(0xffffff, 2.3); key.position.set(8, 16, 14); scene.add(key);
  const rim = new THREE.DirectionalLight(0x7c5cff, 1.2); rim.position.set(-10, 6, -8); scene.add(rim);
  const fill = new THREE.DirectionalLight(0x4dd7ff, 0.7); fill.position.set(-9, 10, 12); scene.add(fill);

  const player = new THREE.Group();
  scene.add(player);

  let texture = null;
  let capeTexture = null;
  let currentSkin = null;
  let currentModel = 'classic';
  let currentCape = null;
  let hasOverlay = false;
  let autoRotate = true;
  let userInteracting = false;
  let lastInteraction = 0;
  let inertiaY = 0;
  let inertiaX = 0;
  let raf = 0;
  let visible = true;
  let disposed = false;

  function makeTexture(canvasEl, nearest = true) {
    const t = new THREE.CanvasTexture(canvasEl);
    t.flipY = false;
    t.colorSpace = THREE.SRGBColorSpace;
    t.magFilter = nearest ? THREE.NearestFilter : THREE.LinearFilter;
    t.minFilter = nearest ? THREE.NearestFilter : THREE.LinearFilter;
    t.generateMipmaps = false;
    t.needsUpdate = true;
    return t;
  }

  async function imageToTexture(dataUrl) {
    const img = await loadImage(dataUrl);
    const c = document.createElement('canvas');
    c.width = 64; c.height = img.height === 32 ? 32 : 64;
    const ctx = c.getContext('2d');
    ctx.imageSmoothingEnabled = false;
    ctx.clearRect(0, 0, c.width, c.height);
    ctx.drawImage(img, 0, 0, 64, c.height);
    return { texture: makeTexture(c), height: c.height };
  }

  function clearPlayer() {
    while (player.children.length) {
      const ch = player.children.pop();
      ch.traverse?.((o) => {
        if (o.geometry) o.geometry.dispose();
        if (o.material) {
          const mats = Array.isArray(o.material) ? o.material : [o.material];
          mats.forEach((m) => { if (m !== undefined) m.dispose(); });
        }
      });
    }
  }

  function addMesh(texW, texH, texD, sizeW, sizeH, sizeD, u, v, x, y, z, mat, overlay = false) {
    const geo = buildBoxGeometry(texW, texH, texD, sizeW, sizeH, sizeD, u, v);
    const mesh = new THREE.Mesh(geo, mat);
    mesh.position.set(x, y, z);
    if (overlay) mesh.renderOrder = 2;
    player.add(mesh);
    return mesh;
  }

  function rebuildGeometry() {
    clearPlayer();
    if (!texture) return;
    const slim = currentModel === 'slim';
    const armW = slim ? 3 : 4;
    const baseMat = new THREE.MeshLambertMaterial({ map: texture });
    const overlayMat = hasOverlay ? new THREE.MeshLambertMaterial({
      map: texture, transparent: true, alphaTest: 0.06, depthWrite: false,
    }) : null;

    // 躯干 (8x12x4)
    addMesh(8, 12, 4, 8, 12, 4, 16, 16, 0, 18, 0, baseMat);
    // 头 (8x8x8)
    addMesh(8, 8, 8, 8, 8, 8, 0, 0, 0, 28, 0, baseMat);
    // 右臂 (-X)，在角色右侧
    addMesh(armW, 12, 4, armW, 12, 4, 40, 16, -(4 + armW / 2), 18, 0, baseMat);
    // 左臂 (+X)
    addMesh(armW, 12, 4, armW, 12, 4, 32, 48, (4 + armW / 2), 18, 0, baseMat);
    // 右腿 (-X)
    addMesh(4, 12, 4, 4, 12, 4, 0, 16, -2, 6, 0, baseMat);
    // 左腿 (+X)
    addMesh(4, 12, 4, 4, 12, 4, 16, 48, 2, 6, 0, baseMat);

    if (overlayMat) {
      const g = 0.45;
      addMesh(8, 12, 4, 8 + g, 12 + g, 4 + g, 16, 32, 0, 18, 0, overlayMat, true);
      addMesh(8, 8, 8, 8 + g, 8 + g, 8 + g, 32, 0, 0, 28, 0, overlayMat, true);
      addMesh(armW, 12, 4, armW + g, 12 + g, 4 + g, 40, 32, -(4 + armW / 2), 18, 0, overlayMat, true);
      addMesh(armW, 12, 4, armW + g, 12 + g, 4 + g, 48, 48, (4 + armW / 2), 18, 0, overlayMat, true);
      addMesh(4, 12, 4, 4 + g, 12 + g, 4 + g, 0, 32, -2, 6, 0, overlayMat, true);
      addMesh(4, 12, 4, 4 + g, 12 + g, 4 + g, 0, 48, 2, 6, 0, overlayMat, true);
    }

    // 披风（可选）：挂在背后 -Z
    if (capeTexture) {
      const capeMat = new THREE.MeshBasicMaterial({ map: capeTexture, side: THREE.DoubleSide, transparent: true, alphaTest: 0.05 });
      const capeGeo = new THREE.PlaneGeometry(10, 16);
      const cape = new THREE.Mesh(capeGeo, capeMat);
      cape.position.set(0, 17.5, -2.35);
      player.add(cape);
    }
  }

  async function setSkinImpl(dataUrl, model, capeDataUrl) {
    currentModel = model === 'slim' ? 'slim' : 'classic';
    if (!dataUrl) return;
    try {
      const { texture: tex, height } = await imageToTexture(dataUrl);
      if (disposed) { tex.dispose(); return; }
      if (texture) texture.dispose();
      texture = tex;
      currentSkin = dataUrl;
      hasOverlay = height >= 64;
      if (capeDataUrl !== undefined) {
        currentCape = capeDataUrl;
        if (capeTexture) { capeTexture.dispose(); capeTexture = null; }
        if (capeDataUrl) {
          try { capeTexture = (await imageToTexture(capeDataUrl)).texture; } catch { capeTexture = null; }
        }
      }
      rebuildGeometry();
    } catch (err) {
      callbacks.onError?.(err?.message || '皮肤纹理加载失败');
    }
  }

  function setCape(capeDataUrl) {
    currentCape = capeDataUrl;
    if (capeTexture) { capeTexture.dispose(); capeTexture = null; }
    if (!capeDataUrl) { rebuildGeometry(); return; }
    imageToTexture(capeDataUrl).then(({ texture: tex }) => {
      if (disposed) { tex.dispose(); return; }
      capeTexture = tex;
      rebuildGeometry();
    }).catch(() => {});
  }

  function resize() {
    const rect = canvas.getBoundingClientRect();
    const w = Math.max(1, Math.round(rect.width));
    const h = Math.max(1, Math.round(rect.height));
    renderer.setSize(w, h, false);
    camera.aspect = w / h;
    camera.updateProjectionMatrix();
  }
  const ro = new ResizeObserver(resize);
  ro.observe(canvas);
  resize();

  // 指针交互
  let dragging = false;
  let lastX = 0, lastY = 0, lastT = 0;
  canvas.addEventListener('pointerdown', (e) => {
    dragging = true;
    userInteracting = true;
    lastInteraction = performance.now();
    lastX = e.clientX; lastY = e.clientY; lastT = performance.now();
    inertiaY = 0; inertiaX = 0;
    canvas.setPointerCapture?.(e.pointerId);
    e.preventDefault();
  });
  canvas.addEventListener('pointermove', (e) => {
    if (!dragging) return;
    const now = performance.now();
    const dx = e.clientX - lastX, dy = e.clientY - lastY;
    const dt = Math.max(8, now - lastT);
    player.rotation.y += dx * 0.011;
    player.rotation.x = Math.max(-0.42, Math.min(0.38, player.rotation.x + dy * 0.007));
    inertiaY = (dx * 0.011) / (dt / 16.67);
    inertiaX = (dy * 0.007) / (dt / 16.67);
    lastX = e.clientX; lastY = e.clientY; lastT = now;
    lastInteraction = now;
  });
  const endDrag = (e) => {
    if (!dragging) return;
    dragging = false;
    userInteracting = false;
    lastInteraction = performance.now();
    canvas.releasePointerCapture?.(e.pointerId);
  };
  canvas.addEventListener('pointerup', endDrag);
  canvas.addEventListener('pointercancel', endDrag);
  canvas.addEventListener('pointerleave', endDrag);
  canvas.addEventListener('wheel', (e) => {
    e.preventDefault();
    camDist = Math.max(56, Math.min(124, camDist + Math.sign(e.deltaY) * 4));
    camera.position.z = camDist;
    camera.lookAt(0, 16.2, 0);
  }, { passive: false });
  canvas.addEventListener('dblclick', () => reset());

  let pinchStart = 0, pinchDist = 78;
  canvas.addEventListener('touchstart', (e) => {
    if (e.touches.length === 2) {
      pinchStart = Math.hypot(e.touches[0].clientX - e.touches[1].clientX, e.touches[0].clientY - e.touches[1].clientY);
      pinchDist = camDist;
    }
  }, { passive: true });
  canvas.addEventListener('touchmove', (e) => {
    if (e.touches.length === 2 && pinchStart > 0) {
      const d = Math.hypot(e.touches[0].clientX - e.touches[1].clientX, e.touches[0].clientY - e.touches[1].clientY);
      camDist = Math.max(56, Math.min(124, pinchDist * (pinchStart / Math.max(10, d))));
      camera.position.z = camDist;
      camera.lookAt(0, 17.2, 0);
      e.preventDefault();
    }
  }, { passive: false });
  canvas.addEventListener('touchend', () => { if (!dragging) pinchStart = 0; });

  function reset() {
    player.rotation.set(0, -0.32, 0);
    player.position.y = 0;
    camDist = 78;
    camera.position.z = camDist;
    camera.lookAt(0, 16.2, 0);
    inertiaY = 0; inertiaX = 0;
    lastInteraction = performance.now();
  }
  reset();

  let lastTime = performance.now();
  function frame(now) {
    raf = requestAnimationFrame(frame);
    const dt = Math.min(50, now - lastTime);
    lastTime = now;
    if (!visible) return;
    if (!dragging) {
      if (Math.abs(inertiaY) > 0.0005 || Math.abs(inertiaX) > 0.0005) {
        player.rotation.y += inertiaY * (dt / 16.67);
        player.rotation.x = Math.max(-0.42, Math.min(0.38, player.rotation.x + inertiaX * (dt / 16.67)));
        const damp = Math.pow(0.93, dt / 16.67);
        inertiaY *= damp; inertiaX *= damp;
      } else if (autoRotate && !userInteracting && now - lastInteraction > 1800) {
        player.rotation.y += 0.0042 * (dt / 16.67);
      }
    }
    // 柔和上下浮动
    player.position.y = Math.sin(now / 1600) * 0.35;
    renderer.render(scene, camera);
  }
  raf = requestAnimationFrame(frame);

  // 页面不可见时暂停渲染
  const io = new IntersectionObserver((entries) => {
    visible = entries[0]?.isIntersecting ?? true;
  }, { threshold: 0.01 });
  io.observe(canvas);

  return {
    setSkin: setSkinImpl,
    setCape,
    setAutoRotate(v) { autoRotate = !!v; },
    reset,
    resize,
    dispose() {
      disposed = true;
      cancelAnimationFrame(raf);
      ro.disconnect(); io.disconnect();
      clearPlayer();
      if (texture) texture.dispose();
      if (capeTexture) capeTexture.dispose();
      renderer.dispose();
    },
  };
}