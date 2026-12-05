from pathlib import Path
import re, subprocess, tempfile
p = Path("index.html")
raw = p.read_bytes()
original = raw.decode("utf-8")
s = original
def replace(a,b):
    global s
    if s.count(a) != 1:
        raise RuntimeError("Unexpected patch context: " + a[:100])
    s = s.replace(a,b,1)
replace("const sections = Array.from(document.querySelectorAll('#content > section'));", """const sections = Array.from(document.querySelectorAll('#content > section, #recruitment'));
  const normalize = value => String(value).toLocaleLowerCase('ru-RU').replace(/ё/g, 'е').replace(/\\s+/g, ' ').trim();
  const searchable = new Map(sections.map(section => [section, normalize(section.textContent + ' ' + Array.from(section.querySelectorAll('img[alt]'), img => img.alt).join(' '))]));""")
replace("const query = search.value.trim().toLocaleLowerCase('ru-RU');","const query = normalize(search.value);\n    const words = query.split(' ').filter(Boolean);")
replace("const match = !query || section.textContent.toLocaleLowerCase('ru-RU').includes(query);","const match = words.every(word => searchable.get(section).includes(word));")
replace("link.hidden = Boolean(query) && (!section || section.hidden);","link.hidden = Boolean(query) && (!section || Boolean(section.closest('[hidden]')));")
replace("    applySearch();\n    search.focus();","    search.dispatchEvent(new Event('input', {bubbles:true}));\n    search.focus();")
replace("  const themeButton = document.getElementById('themeToggle');\n  themeButton.addEventListener","  const themeButton = document.getElementById('themeToggle');\n  try { const theme = localStorage.getItem('df_portal_theme'); if (theme === 'light' || theme === 'dark') { document.body.dataset.theme = theme; themeButton.textContent = theme === 'light' ? 'Тёмная тема' : 'Светлая тема'; } } catch (e) {}\n  themeButton.addEventListener")
replace("    themeButton.textContent = isLight ? 'Тёмная тема' : 'Светлая тема';","    themeButton.textContent = isLight ? 'Тёмная тема' : 'Светлая тема';\n    try { localStorage.setItem('df_portal_theme', document.body.dataset.theme); } catch (e) {}")
replace("  let saved = storage.get(savedKey, []);\n  let recent = storage.get(recentKey, []);","  const validIds = new Set(sections.map(section => section.id));\n  function readIds(key) { const data = storage.get(key, []); return Array.isArray(data) ? [...new Set(data.filter(id => validIds.has(id)))] : []; }\n  let saved = readIds(savedKey);\n  let recent = readIds(recentKey);")
replace("    if (!saved.length) { box.textContent = 'Вы пока не добавили разделы в избранное.'; }\n    else {","    if (box && !saved.length) { box.textContent = 'Вы пока не добавили разделы в избранное.'; }\n    else if (box) {")
replace("    document.querySelectorAll('.portal-bookmark').forEach(btn => btn.setAttribute('aria-pressed', String(saved.includes(btn.dataset.target))));","    document.querySelectorAll('.portal-bookmark').forEach(btn => {\n      const active = saved.includes(btn.dataset.target);\n      btn.setAttribute('aria-pressed', String(active));\n      btn.textContent = active ? '★ В избранном' : '☆ В избранное';\n    });")
replace("""  sections.forEach(section => {
    const observer = new IntersectionObserver(entries => {
      entries.forEach(entry => { if (entry.isIntersecting) setRecent(entry.target.id); });
    }, { threshold: 0.35 });
    observer.observe(section);
  });""","""  if ('IntersectionObserver' in window) {
    const recentObserver = new IntersectionObserver(entries => {
      entries.forEach(entry => { if (entry.isIntersecting && !entry.target.hidden) setRecent(entry.target.id); });
    }, { rootMargin: '-15% 0px -65% 0px' });
    sections.forEach(section => recentObserver.observe(section));
  }""")
replace("document.getElementById('showSaved').addEventListener","document.getElementById('showSaved')?.addEventListener")
replace("document.getElementById('savedList').scrollIntoView","document.getElementById('savedList')?.scrollIntoView")
replace("document.getElementById('clearSaved').addEventListener","document.getElementById('clearSaved')?.addEventListener")
replace("  if ('IntersectionObserver' in window) {\n    const observer = new IntersectionObserver(entries => {","""  document.addEventListener('click', event => {
    const link = event.target.closest?.('a[href^="#"]');
    if (!link || event.defaultPrevented || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
    const target = document.getElementById(link.getAttribute('href').slice(1));
    if (target && (target.closest('[hidden]') || target.id === 'portalHome') && search.value) {
      search.value = ''; search.dispatchEvent(new Event('input', {bubbles:true}));
    }
  }, true);
  window.addEventListener('hashchange', () => {
    const target = document.getElementById(location.hash.slice(1));
    if (target?.closest('[hidden]')) { search.value = ''; search.dispatchEvent(new Event('input', {bubbles:true})); target.scrollIntoView(); }
  });
  applySearch();
  if ('IntersectionObserver' in window) {
    const observer = new IntersectionObserver(entries => {""")
replace("""    if(coverSearch.value.trim()){
      document.getElementById('content')?.scrollIntoView({behavior:'smooth',block:'start'});
    }""","""  });
  coverSearch.addEventListener('keydown', event => {
    if (event.key === 'Enter' && coverSearch.value.trim()) {
      event.preventDefault();
      const first = document.querySelector('#recruitment:not([hidden]), #content > section:not([hidden])');
      (first || document.getElementById('noResults'))?.scrollIntoView({block:'start'});
    }""")
replace("""clone.querySelectorAll('input,button,label[for="siteSearch"],#searchStatus').forEach(el=>el.remove());""","""clone.querySelectorAll('input,button,label[for="siteSearch"],#searchStatus').forEach(el=>el.remove());
  clone.querySelectorAll('a[hidden]').forEach(a=>a.hidden=false);""")
replace("    drawer.classList.add('df-index-visible');","    drawer.style.removeProperty('display');\n    drawer.classList.add('df-index-visible');")
replace("      drawer.style.display='none';","      drawer.style.removeProperty('display');")
replace("  closeBtn.addEventListener('click',closeDrawer);","  closeBtn.addEventListener('click',()=>{closeDrawer();openBtn.focus();});\n  document.addEventListener('keydown',event=>{if(event.key==='Escape' && drawer.classList.contains('df-index-visible')){closeDrawer();openBtn.focus();}});")
def cover(html):
    return html[html.index('<section class="df-cover"'):html.index('<section class="df-hero" id="recruitment"')]
assert cover(original) == cover(s)
for pattern in (r'<style\b[^>]*>[\s\S]*?</style>',r'<img\b[^>]*>'):
    assert re.findall(pattern,original) == re.findall(pattern,s)
with tempfile.TemporaryDirectory() as d:
    for i, script in enumerate(re.findall(r'<script[^>]*>([\s\S]*?)</script>',s)):
        js = Path(d)/f"script-{i}.js"
        js.write_text(script, encoding="utf-8")
        subprocess.run(["node","--check",str(js)],check=True)
p.write_bytes(s.encode("utf-8"))
print("Verified unchanged cover, styles, images and JavaScript syntax.")
