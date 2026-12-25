// Sayfa çizilmeden önce çalışır; koyu görünümde beyaz parlama olmaz. Aynı kural src/lib/theme.ts içinde.
// Güvenlik kuralı (CSP) sayfa içi koda izin vermediği için ayrı dosyadadır.
try {
  var t = localStorage.getItem('lumo-gorunum')
  if (t === 'dark' || (t !== 'light' && matchMedia('(prefers-color-scheme: dark)').matches)) document.documentElement.classList.add('dark')
} catch (e) { /* depolama kapalıysa açık görünümle başlar */ }
