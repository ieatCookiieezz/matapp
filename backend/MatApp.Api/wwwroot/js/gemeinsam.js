// MatApp – gemeinsame Funktionen der Weboberfläche (Büro, Konto, Anmeldung)
'use strict';

const API = '/api/v1';

// Status: gleicher Text, gleiches Symbol, gleiche Farbe auf Handy, Tablet und PC (UA7)
const STATUS = {
  ANGEFORDERT:   { text: 'Angefordert',   symbol: '●', farbe: '#1d4f91' },
  RUECKFRAGE:    { text: 'Rückfrage',     symbol: '?', farbe: '#8a5a00' },
  FREIGEGEBEN:   { text: 'Freigegeben',   symbol: '✓', farbe: '#1e6b34' },
  ABGELEHNT:     { text: 'Abgelehnt',     symbol: '✕', farbe: '#b3261e' },
  GEPACKT:       { text: 'Gepackt',       symbol: '▣', farbe: '#5b3a91' },
  GELIEFERT:     { text: 'Geliefert',     symbol: '➜', farbe: '#00636b' },
  ABGESCHLOSSEN: { text: 'Abgeschlossen', symbol: '■', farbe: '#3d4650' },
  STORNIERT:     { text: 'Storniert',     symbol: '⊘', farbe: '#6b6b6b' },
};
const STATUS_WEG = ['ANGEFORDERT', 'FREIGEGEBEN', 'GEPACKT', 'GELIEFERT', 'ABGESCHLOSSEN'];

const Sitzung = {
  get token() { return sessionStorage.getItem('matapp.token'); },
  set token(t) { t ? sessionStorage.setItem('matapp.token', t) : sessionStorage.removeItem('matapp.token'); },
  get ich() { try { return JSON.parse(sessionStorage.getItem('matapp.ich')); } catch { return null; } },
  set ich(v) { v ? sessionStorage.setItem('matapp.ich', JSON.stringify(v)) : sessionStorage.removeItem('matapp.ich'); },
  hat(...rollen) { const r = this.ich?.rollen || []; return rollen.some(x => r.includes(x)); },
  abmelden() { this.token = null; this.ich = null; location.href = '/'; },
};

class ApiFehler extends Error {
  constructor(status, daten) { super(daten?.fehler || `Fehler ${status}`); this.status = status; this.code = daten?.code; }
}

async function api(methode, pfad, body, opt = {}) {
  const headers = { ...(opt.headers || {}) };
  if (Sitzung.token && !opt.ohneToken) headers.Authorization = 'Bearer ' + Sitzung.token;
  let inhalt;
  if (body instanceof FormData || typeof body === 'string') inhalt = body;
  else if (body !== undefined) { headers['Content-Type'] = 'application/json'; inhalt = JSON.stringify(body); }
  if (typeof body === 'string') headers['Content-Type'] = 'text/csv';
  let r;
  try { r = await fetch(API + pfad, { method: methode, headers, body: inhalt, credentials: opt.credentials || 'same-origin' }); }
  catch { throw new ApiFehler(0, { fehler: 'Server nicht erreichbar. Netzwerk prüfen.' }); }
  if (r.status === 401 && !opt.ohneUmleitung) { Sitzung.abmelden(); throw new ApiFehler(401, { fehler: 'Bitte neu anmelden.' }); }
  if (opt.blob) { if (!r.ok) throw new ApiFehler(r.status, await r.json().catch(() => null)); return r.blob(); }
  const daten = r.status === 204 ? null : await r.json().catch(() => null);
  if (!r.ok) throw new ApiFehler(r.status, daten);
  return daten;
}

// --- kleine Helfer ---
const $ = (sel, wurzel = document) => wurzel.querySelector(sel);
const $$ = (sel, wurzel = document) => [...wurzel.querySelectorAll(sel)];
function esc(s) { return String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c])); }
function datum(d) { return d ? new Date(d).toLocaleDateString('de-DE') : '–'; }
function zeit(d) { return d ? new Date(d).toLocaleString('de-DE', { day: '2-digit', month: '2-digit', hour: '2-digit', minute: '2-digit' }) : '–'; }
function uhr(d) { return d ? new Date(d).toLocaleTimeString('de-DE', { hour: '2-digit', minute: '2-digit' }) : '–'; }
function zahl(n) { return n == null ? '' : Number(n).toLocaleString('de-DE', { maximumFractionDigits: 2 }); }
function euro(n) { return n == null ? '–' : Number(n).toLocaleString('de-DE', { style: 'currency', currency: 'EUR' }); }
function statusChip(s) {
  const m = STATUS[s] || { text: s, symbol: '', farbe: '#333' };
  return `<span class="status" style="color:${m.farbe}" title="Status: ${esc(m.text)}"><span aria-hidden="true">${m.symbol}</span>${esc(m.text)}</span>`;
}
function statusLeiste(s) {
  if (['ABGELEHNT', 'STORNIERT', 'RUECKFRAGE'].includes(s)) {
    return `<div class="statusleiste" role="img" aria-label="Status ${esc(STATUS[s].text)}">${STATUS_WEG.map((x, i) =>
      `<span class="${s === 'RUECKFRAGE' && i === 0 ? 'jetzt' : ''}">${STATUS[x].symbol} ${STATUS[x].text}</span>`).join('')}</div>
      <div>${statusChip(s)}</div>`;
  }
  const pos = STATUS_WEG.indexOf(s);
  return `<div class="statusleiste" role="img" aria-label="Status ${esc(STATUS[s]?.text)}, Schritt ${pos + 1} von ${STATUS_WEG.length}">${STATUS_WEG.map((x, i) =>
    `<span class="${i < pos ? 'erledigt' : i === pos ? 'jetzt' : ''}">${STATUS[x].symbol} ${STATUS[x].text}</span>`).join('')}</div>`;
}
function meldung(ziel, text, art = 'fehler') {
  const el = typeof ziel === 'string' ? $(ziel) : ziel;
  if (!el) return alert(text);
  el.innerHTML = text ? `<div class="meldung ${art}" role="${art === 'fehler' ? 'alert' : 'status'}">${esc(text)}</div>` : '';
  if (text && art === 'ok') setTimeout(() => { if (el.textContent.includes(text)) el.innerHTML = ''; }, 5000);
}
function uuid() {
  if (crypto.randomUUID) return crypto.randomUUID();
  const b = crypto.getRandomValues(new Uint8Array(16)); b[6] = (b[6] & 15) | 64; b[8] = (b[8] & 63) | 128;
  const h = [...b].map(x => x.toString(16).padStart(2, '0')).join('');
  return `${h.slice(0, 8)}-${h.slice(8, 12)}-${h.slice(12, 16)}-${h.slice(16, 20)}-${h.slice(20)}`;
}
async function bildLaden(url) { return URL.createObjectURL(await api('GET', url.replace(API, ''), undefined, { blob: true })); }

async function anmeldungPruefen() {
  if (!Sitzung.token) { location.href = '/?zurueck=' + encodeURIComponent(location.pathname + location.hash); return null; }
  try { const ich = await api('GET', '/me'); Sitzung.ich = ich; return ich; } catch { return null; }
}
