#!/usr/bin/env python3
"""One-time, idempotent maintenance of the DELTA FORCE static portal."""
from pathlib import Path
import base64, hashlib, re

ROOT = Path(__file__).resolve().parents[1]
PAGE = ROOT / "index.html"
original = PAGE.read_text(encoding="utf-8")
MARK = "// DF_STABILITY_2026_12_04"
if MARK in original:
    print("Already applied.")
    raise SystemExit(0)

scripts = re.findall(r"<script\b[^>]*>[\s\S]*?</script>", original, flags=re.I)
if len(scripts) != 5:
    raise RuntimeError("Unexpected source; refusing to overwrite.")

def change(src, old, new):
    if src.count(old) != 1:
        raise RuntimeError("Missing or ambiguous source: " + old[:80])
    return src.replace(old, new, 1)

main = r"""<script>
(() => {
  // DF_STABILITY_2026_12_04
  'use strict';
  const byId = id => document.getElementById(id);
  const search = byId('siteSearch'), cover = byId('portalSearch');
  const status = byId('searchStatus'), noResults = byId('noResults');
  const sections = [...document.querySelectorAll('#content > section[id]')];
  const recruitment = byId('recruitment');
  if (recruitment && !sections.includes(recruitment)) sections.unshift(recruitment);
  const links = [...document.querySelectorAll('#toc a[href^="#"]')];
  const storage = {
    get(k, fallback) { try { return JSON.parse(localStorage.getItem(k)) ?? fallback; } catch (_) { return fallback; } },
    set(k, v) { try { localStorage.setItem(k, JSON.stringify(v)); } catch (_) {} }
  };
  const normalize = s => String(s).toLocaleLowerCase('ru-RU').replace(/ё/g,'е').replace(/[‐‑‒–—−]/g,'-').replace(/\s+/g,' ').trim();
  const index = new Map(sections.map(s => [s,normalize(s.textContent)]));
  const sectionFor = target => sections.find(s => s === target || s.contains(target));
  let query = '';
  function applySearch(value) {
    query = normalize(value);
    for(const input of [search,cover]) if(input && input.value !== value) input.value = value;
    const words = query.split(' ').filter(Boolean);
    let count = 0;
    for(const s of sections) {
      s.hidden = !words.every(w => index.get(s).includes(w));
      if(!s.hidden) count++;
    }
    for(const a of links) {
      const t = byId(a.getAttribute('href').slice(1)), s = t && sectionFor(t);
      a.hidden = Boolean(query && s && s.hidden);
    }
    if(noResults) noResults.hidden = count !== 0;
    if(status) status.textContent = query ? 'Найдено разделов: '+count+' из '+sections.length : 'Показаны все '+sections.length+' разделов';
  }
  for(const input of [search,cover].filter(Boolean)) {
    input.addEventListener('input',()=>applySearch(input.value));
    input.addEventListener('keydown',e=>{
      if(e.key==='Enter' && query) { e.preventDefault(); (sections.find(s=>!s.hidden)||noResults)?.scrollIntoView({block:'start'}); }
      if(e.key==='Escape' && input.value) { e.preventDefault(); applySearch(''); }
    });
  }
  for(const [button,input] of [[byId('clearSearch'),search],[byId('portalSearchClear'),cover]]) {
    button?.addEventListener('click',()=>{applySearch('');input?.focus();});
  }
  function reveal(target) {
    if(query && target && sectionFor(target)?.hidden) applySearch('');
  }
  document.addEventListener('click',e=>{
    const a=e.target.closest?.('a[href^="#"]');
    if(a) reveal(byId(a.getAttribute('href').slice(1)));
  },true);
  window.addEventListener('hashchange',()=>{
    let id=location.hash.slice(1);
    try{id=decodeURIComponent(id);}catch(_){}
    const t=byId(id), hidden=t && sectionFor(t)?.hidden;
    reveal(t);
    if(hidden)t.scrollIntoView({block:'start'});
  });
  const themeButton=byId('themeToggle');
  function setTheme(theme) {
    const light=theme==='light';
    document.body.dataset.theme=light?'light':'dark';
    if(themeButton){
      themeButton.textContent=light?'Тёмная тема':'Светлая тема';
      themeButton.setAttribute('aria-pressed',String(light));
    }
  }
  setTheme(storage.get('df_portal_theme_v1','dark'));
  themeButton?.addEventListener('click',()=>{
    const theme=document.body.dataset.theme==='light'?'dark':'light';
    setTheme(theme);storage.set('df_portal_theme_v1',theme);
  });
  byId('printButton')?.addEventListener('click',()=>window.print());
  const savedKey='df_portal_saved_v1',recentKey='df_portal_recent_v1';
  const valid=new Set(sections.map(s=>s.id));
  const readIds=k=>{const v=storage.get(k,[]);return Array.isArray(v)?[...new Set(v.filter(id=>valid.has(id)))]:[];};
  let saved=readIds(savedKey),recent=readIds(recentKey).slice(0,5);
  function sectionLink(id){
    const a=document.createElement('a');a.href='#'+id;a.style.color='inherit';
    a.textContent=byId(id)?.querySelector('h2,h3')?.textContent||id;return a;
  }
  function renderSaved(){
    const box=byId('savedList');
    if(box){
      box.replaceChildren();
      if(!saved.length)box.textContent='Вы пока не добавили разделы в избранное.';
      else saved.forEach(id=>{const div=document.createElement('div');div.append(sectionLink(id));box.append(div);});
    }
    document.querySelectorAll('.portal-bookmark').forEach(b=>{
      const active=saved.includes(b.dataset.target);
      b.setAttribute('aria-pressed',String(active));b.textContent=active?'★ В избранном':'☆ В избранное';
    });
  }
  document.querySelectorAll('#content > section[id]').forEach(s=>{
    const heading=s.querySelector('h2,h3');if(!heading)return;
    const b=document.createElement('button');b.className='portal-bookmark';b.type='button';b.dataset.target=s.id;
    b.addEventListener('click',()=>{
      saved=saved.includes(s.id)?saved.filter(id=>id!==s.id):[...saved,s.id];
      storage.set(savedKey,saved);renderSaved();
    });
    heading.insertAdjacentElement('afterend',b);
  });
  renderSaved();
  function setRecent(id){
    if(recent[0]!==id){recent=[id,...recent.filter(x=>x!==id)].slice(0,5);storage.set(recentKey,recent);}
    byId('recentSection')?.replaceChildren(sectionLink(id));
  }
  if(recent.length)setRecent(recent[0]);
  byId('showSaved')?.addEventListener('click',()=>byId('savedList')?.scrollIntoView({block:'center'}));
  byId('clearSaved')?.addEventListener('click',()=>{saved=[];storage.set(savedKey,saved);renderSaved();});
  if('IntersectionObserver' in window){
    const observer=new IntersectionObserver(entries=>{
      const active=entries.filter(e=>e.isIntersecting&&!e.target.hidden).sort((a,b)=>Math.abs(a.boundingClientRect.top)-Math.abs(b.boundingClientRect.top))[0];
      if(!active)return;
      const id=active.target.id;setRecent(id);
      links.forEach(a=>{if(a.getAttribute('href')==='#'+id)a.setAttribute('aria-current','location');else a.removeAttribute('aria-current');});
    },{rootMargin:'-12% 0px -65% 0px'});
    sections.forEach(s=>observer.observe(s));
  }
  applySearch(cover?.value||search?.value||'');
})();
</script>"""
drawer = change(scripts[2], "clone.querySelectorAll('input,button,label[for=\"siteSearch\"],#searchStatus').forEach(el=>el.remove());", """clone.querySelectorAll('input,button,label[for="siteSearch"],#searchStatus').forEach(el=>el.remove());
  clone.querySelectorAll('[id]').forEach(el=>el.removeAttribute('id'));
  clone.querySelectorAll('a').forEach(a=>{a.hidden=false;a.removeAttribute('aria-current');});""")
drawer = change(drawer, "closeBtn.addEventListener('click',closeDrawer);", """closeBtn.addEventListener('click',()=>{closeDrawer();openBtn.focus();});
  document.addEventListener('keydown',e=>{if(e.key==='Escape' && drawer.classList.contains('df-index-visible')){closeDrawer();openBtn.focus();}});""")
drawer = change(drawer, "empty.style.display=visible?'none':'block';", "if(empty)empty.style.display=visible?'none':'block';")
updated = change(original, scripts[0], main)
updated = change(updated, scripts[2], drawer)
updated = change(updated, scripts[3], "")
updated = change(updated, scripts[4], "")

pattern = re.compile(r"data:image/[^;]+;base64,([A-Za-z0-9+/=]+)")
assets = {}
def externalize(match):
    data = base64.b64decode(match.group(1), validate=True)
    if data.startswith(b"\x89PNG\r\n\x1a\n"): ext = "png"
    elif data.startswith(b"\xff\xd8\xff"): ext = "jpg"
    elif data[:4] == b"RIFF" and data[8:12] == b"WEBP": ext = "webp"
    else: raise RuntimeError("Unknown image format")
    filename = "assets/portal/" + hashlib.sha256(data).hexdigest()[:20] + "." + ext
    assets[filename] = data
    return filename
updated = pattern.sub(externalize, updated)
def static_markup(text):
    text = re.sub(r"<script\b[^>]*>[\s\S]*?</script>", "", text, flags=re.I)
    return re.sub(r"\s+", "", text)
expected = pattern.sub(externalize, original)
if static_markup(expected) != static_markup(updated):
    raise RuntimeError("Visual markup or CSS changed unexpectedly")
for filename, data in assets.items():
    path = ROOT / filename
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_bytes(data)
    assert path.read_bytes() == data
PAGE.write_text(updated, encoding="utf-8")
print("HTML bytes:", len(original.encode()), "->", len(updated.encode()), "; distinct images:", len(assets))
