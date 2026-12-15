// MatApp – Büro-Oberfläche (PC). Eingang und Entscheidung auf einer Seite (A2 Kap. 5.3)
'use strict';

const zustand = { liste: [], gewaehlt: null, projekte: [], sort: { feld: 'eingegangenAm', ab: true }, timer: null };
const inhalt = $('#inhalt');

// ---------------------------------------------------------------- Dialog
function dialog(titel, html, pruefen) {
  return new Promise(res => {
    const d = $('#dlg');
    $('#dlgTitel').textContent = titel;
    $('#dlgText').innerHTML = html;
    $('#dlgFehler').innerHTML = '';
    const ok = async e => {
      if (e.submitter?.value !== 'ok') return;
      if (pruefen) {
        const fehler = await pruefen();
        if (fehler) { e.preventDefault(); meldung('#dlgFehler', fehler); return; }
      }
    };
    $('#dlgForm').onsubmit = ok;
    d.onclose = () => res(d.returnValue === 'ok');
    d.returnValue = '';
    d.showModal();
    ($('textarea, input, select', d) || $('#dlgOk')).focus();
  });
}

// ---------------------------------------------------------------- Navigation
const seiten = {
  eingang: () => listeSeite(true), alle: () => listeSeite(false), erfassen: erfassenSeite,
  stammdaten: stammdatenSeite, bestand: bestandSeite, berichte: berichteSeite,
  personen: personenSeite, geraete: geraeteSeite, tickets: ticketsSeite,
};
function navigieren() {
  clearInterval(zustand.timer);
  let seite = location.hash.slice(1) || (Sitzung.hat('BUERO', 'GF') ? 'eingang' : 'geraete');
  const link = $(`nav a[href="#${seite}"]`);
  if (!link || link.hidden) seite = Sitzung.hat('BUERO', 'GF') ? 'eingang' : 'geraete';
  $$('nav a').forEach(a => a.classList.toggle('aktiv', a.getAttribute('href') === '#' + seite));
  seiten[seite]?.();
}

(async () => {
  const ich = await anmeldungPruefen(); if (!ich) return;
  if (!Sitzung.hat('BUERO', 'GF', 'ADMIN')) { location.href = '/konto.html'; return; }
  $('#wer').textContent = `${ich.name} · ${ich.rollen.join(', ')}`;
  $$('nav a[data-rolle]').forEach(a => a.hidden = !Sitzung.hat(...a.dataset.rolle.split(' ')));
  if (Sitzung.hat('BUERO', 'GF')) zustand.projekte = await api('GET', '/projekte');
  window.addEventListener('hashchange', navigieren);
  navigieren();
  if (Sitzung.hat('ADMIN')) { ticketZaehler(); setInterval(ticketZaehler, 60 * 1000); }
  // Token vor Ablauf erneuern (liest AD-Gruppen neu)
  setInterval(async () => { try { const r = await api('POST', '/auth/erneuern'); Sitzung.token = r.token; } catch { } }, 60 * 60 * 1000);
})();

// ---------------------------------------------------------------- Eingang / Alle
async function listeSeite(nurEingang) {
  inhalt.innerHTML = `
    <h1>${nurEingang ? 'Eingang – was zu tun ist' : 'Alle Anforderungen'}</h1>
    <div class="zweispaltig">
      <section>
        <div class="filter">
          <div><label for="fStatus">Status</label><select id="fStatus"><option value="">${nurEingang ? 'zu tun' : 'alle'}</option>
            ${Object.entries(STATUS).map(([k, v]) => `<option value="${k}">${v.symbol} ${v.text}</option>`).join('')}</select></div>
          <div><label for="fProjekt">Projekt</label><select id="fProjekt"><option value="">alle</option>
            ${zustand.projekte.map(p => `<option value="${p.id}">${esc(p.projektNr)} ${esc(p.baustelleOrt)}</option>`).join('')}</select></div>
          <div><label for="fSuche">Suche (Nr., Name, Ort)</label><input id="fSuche" type="search"></div>
          <span class="klein" id="stand" aria-live="polite"></span>
        </div>
        <div id="listeMeldung"></div>
        <div class="karte" style="padding:0;max-height:70vh;overflow:auto"><table id="tab">
          <thead><tr>
            <th data-sort="nr">Nr.</th><th data-sort="status">Status</th><th data-sort="anforderer">Für</th>
            <th data-sort="projekt">Projekt</th><th data-sort="benoetigtBis">Bis</th><th data-sort="eingegangenAm">Eingang</th>
          </tr></thead><tbody></tbody></table></div>
      </section>
      <section id="detail" class="karte" aria-live="polite"><div class="leer">Anforderung links auswählen (Pfeiltasten + Enter).</div></section>
    </div>`;
  const laden = async () => {
    const p = new URLSearchParams();
    const s = $('#fStatus').value;
    if (s) p.set('status', s); else if (nurEingang) p.set('status', 'ANGEFORDERT,RUECKFRAGE,GELIEFERT');
    if ($('#fProjekt').value) p.set('projekt', $('#fProjekt').value);
    if ($('#fSuche').value.trim()) p.set('suche', $('#fSuche').value.trim());
    try {
      zustand.liste = await api('GET', '/anforderungen?' + p);
      tabelleZeichnen();
      $('#stand').textContent = 'Stand ' + uhr(new Date());
      meldung('#listeMeldung', '');
      if (nurEingang) zaehlerSetzen(zustand.liste.filter(a => a.status === 'ANGEFORDERT').length);
    } catch (f) { meldung('#listeMeldung', f.message); }
  };
  ['#fStatus', '#fProjekt'].forEach(id => $(id).addEventListener('change', laden));
  let t; $('#fSuche').addEventListener('input', () => { clearTimeout(t); t = setTimeout(laden, 300); });
  $$('#tab th[data-sort]').forEach(th => th.addEventListener('click', () => {
    const f = th.dataset.sort; zustand.sort = { feld: f, ab: zustand.sort.feld === f ? !zustand.sort.ab : false }; tabelleZeichnen();
  }));
  await laden();
  zustand.timer = setInterval(laden, 60000);   // neue Anforderungen ohne Neuladen innerhalb 60 s (US06)
  if (zustand.gewaehlt && zustand.liste.some(a => a.id === zustand.gewaehlt)) detailZeigen(zustand.gewaehlt);
}

function zaehlerSetzen(n) { const z = $('#zahlEingang'); z.hidden = !n; z.textContent = n; }

function tabelleZeichnen() {
  const { feld, ab } = zustand.sort;
  const wert = a => feld === 'projekt' ? a.projekt?.projektNr || '' : feld === 'status' ? STATUS_WEG.indexOf(a.status) : a[feld] ?? '';
  const daten = [...zustand.liste].sort((x, y) => (wert(x) > wert(y) ? 1 : wert(x) < wert(y) ? -1 : 0) * (ab ? -1 : 1));
  const tb = $('#tab tbody');
  if (!daten.length) { tb.innerHTML = '<tr><td colspan="6" class="leer">Nichts zu tun.</td></tr>'; return; }
  tb.innerHTML = daten.map(a => `
    <tr class="wahl ${a.id === zustand.gewaehlt ? 'gewaehlt' : ''}" tabindex="0" data-id="${a.id}">
      <td>${a.nr}${a.dringlichkeit === 'EILIG' ? ' <span class="eilig" title="eilig">⚡ eilig</span>' : ''}</td>
      <td>${statusChip(a.status)}</td>
      <td>${esc(a.anforderer)}${a.erfasstVon ? `<div class="klein">erfasst: ${esc(a.erfasstVon)}</div>` : ''}</td>
      <td>${a.projekt ? esc(a.projekt.projektNr) + '<div class="klein">' + esc(a.projekt.baustelleOrt) + '</div>' : '<span class="klein">nicht zugeordnet</span>'}</td>
      <td class="${a.ueberfaellig ? 'ueber' : ''}">${datum(a.benoetigtBis)}${a.ueberfaellig ? ' ⚠' : ''}</td>
      <td>${zeit(a.eingegangenAm)}${spaet(a) ? `<div class="klein" title="offline erfasst">erstellt ${zeit(a.erstelltAm)}</div>` : ''}</td>
    </tr>`).join('');
  $$('tr.wahl', tb).forEach(tr => {
    tr.addEventListener('click', () => detailZeigen(tr.dataset.id));
    tr.addEventListener('keydown', e => {
      if (e.key === 'Enter') detailZeigen(tr.dataset.id);
      if (e.key === 'ArrowDown') { e.preventDefault(); tr.nextElementSibling?.focus(); }
      if (e.key === 'ArrowUp') { e.preventDefault(); tr.previousElementSibling?.focus(); }
    });
  });
}
const spaet = a => new Date(a.eingegangenAm) - new Date(a.erstelltAm) > 30 * 60000;

// ---------------------------------------------------------------- Detail + Entscheidung
async function detailZeigen(id) {
  zustand.gewaehlt = id;
  $$('#tab tr.wahl').forEach(tr => tr.classList.toggle('gewaehlt', tr.dataset.id === id));
  const box = $('#detail');
  let a;
  try { a = await api('GET', '/anforderungen/' + id); }
  catch (f) { box.innerHTML = `<div class="meldung fehler">${esc(f.message)}</div>`; return; }
  const ich = Sitzung.ich.id;
  const selbst = a.anforderer.id === ich || a.erfasstVon === Sitzung.ich.name;
  const offen = ['ANGEFORDERT', 'RUECKFRAGE'].includes(a.status);
  const entscheiden = Sitzung.hat('BUERO', 'GF') && offen;
  const preise = a.positionen.some(p => p.einzelpreis != null);
  const summe = a.positionen.reduce((s, p) => s + (p.einzelpreis ?? 0) * (p.mengeGepackt ?? p.menge), 0);

  box.innerHTML = `
    <h2 style="margin-top:0">Anforderung ${a.nr} ${a.dringlichkeit === 'EILIG' ? '<span class="eilig">⚡ eilig</span>' : ''}</h2>
    ${statusLeiste(a.status)}
    <div class="raster klein">
      <div>Für: <b>${esc(a.anforderer.name)}</b>${a.erfasstVon ? `<br>erfasst vom Büro: ${esc(a.erfasstVon)}` : ''}</div>
      <div>Erstellt: ${zeit(a.erstelltAm)}<br>Eingegangen: ${zeit(a.eingegangenAm)}</div>
      <div>Benötigt bis: <b>${datum(a.benoetigtBis)}</b></div>
      ${a.freigegebenVon ? `<div>Freigegeben: ${esc(a.freigegebenVon)}, ${zeit(a.freigegebenAm)}</div>` : ''}
      ${a.uebernommenVon ? `<div>Im Lager übernommen: ${esc(a.uebernommenVon)}, ${zeit(a.uebernommenAm)}</div>` : a.status === 'FREIGEGEBEN' ? '<div>Im Lager: wartet in »Bestellungen«</div>' : ''}
    </div>
    ${a.bemerkung ? `<p><b>Bemerkung:</b> ${esc(a.bemerkung)}</p>` : ''}
    ${a.begruendung ? `<div class="meldung info"><b>Begründung:</b> ${esc(a.begruendung)}</div>` : ''}
    <div style="margin-top:.6rem">
      <label for="dProjekt">Projekt / Kostenstelle ${entscheiden ? '(Pflicht für die Freigabe)' : ''}</label>
      <select id="dProjekt" ${entscheiden ? '' : 'disabled'} style="min-width:60%">
        <option value="">– bitte wählen –</option>
        ${zustand.projekte.map(p => `<option value="${p.id}" ${a.projekt?.id === p.id ? 'selected' : ''}>${esc(p.projektNr)} · ${esc(p.baustelleOrt)} · ${esc(p.kostenstelle)}</option>`).join('')}
      </select>
    </div>
    <h3>Positionen</h3>
    <table><thead><tr><th>#</th><th>Artikel</th><th class="zahl">Menge</th><th>Lagerort</th>${preise ? '<th class="zahl">Preis</th>' : ''}</tr></thead><tbody>
      ${a.positionen.map(p => `<tr><td>${p.nr}</td><td>${esc(p.bezeichnung)}${p.istFreitext ? ' <span class="klein">(Freitext)</span>' : `<div class="klein">${esc(p.artikelNr)}</div>`}</td>
        <td class="zahl">${zahl(p.menge)} ${esc(p.einheit)}${p.mengeGepackt != null && p.mengeGepackt != p.menge ? `<div class="klein">gepackt ${zahl(p.mengeGepackt)}</div>` : ''}</td>
        <td class="klein">${esc(p.lagerort || '–')}</td>${preise ? `<td class="zahl">${euro(p.einzelpreis == null ? null : p.einzelpreis * (p.mengeGepackt ?? p.menge))}</td>` : ''}</tr>`).join('')}
    </tbody>${preise ? `<tfoot><tr><td colspan="4"><b>Summe (bekannte Preise)</b></td><td class="zahl"><b>${euro(summe)}</b></td></tr></tfoot>` : ''}</table>
    <h3>Fotos (${a.fotos.length})</h3>
    <div class="fotos" id="fotos">${a.fotos.length ? '' : '<span class="klein">Keine Fotos.</span>'}</div>
    <div id="aktionMeldung"></div>
    <div class="knoepfe" id="aktionen"></div>
    <h3>Rückfragen und Nachrichten</h3>
    <div class="chat" id="chat">${a.nachrichten.length ? a.nachrichten.map(n => `<div class="n"><b>${esc(n.von)}</b> <span class="klein">${zeit(n.erstelltAm)}</span><br>${esc(n.text)}</div>`).join('') : '<span class="klein">Noch keine Nachrichten.</span>'}</div>
    ${Sitzung.hat('BUERO', 'GF') && !['ABGESCHLOSSEN', 'STORNIERT', 'ABGELEHNT'].includes(a.status) ? `
      <label for="nText" style="margin-top:.5rem">Nachricht an ${esc(a.anforderer.name)}</label>
      <textarea id="nText" maxlength="1000"></textarea>
      <div class="knoepfe"><button type="button" id="nSenden">Nachricht senden</button></div>` : ''}
    <h3>Änderungsverlauf</h3>
    <ol class="verlauf klein">${a.verlauf.map(h => `<li>${zeit(h.geaendertAm)} – ${h.alterStatus && h.alterStatus !== h.neuerStatus ? esc(STATUS[h.alterStatus]?.text) + ' → ' : ''}<b>${esc(STATUS[h.neuerStatus]?.text)}</b> · ${esc(h.von)}${h.geraet ? ' · ' + esc(h.geraet) : ''}${h.kommentar ? ' · „' + esc(h.kommentar) + '“' : ''}</li>`).join('')}</ol>`;

  // Fotos laden (mit Token, deshalb als Blob)
  for (const f of a.fotos) {
    bildLaden(f.url).then(u => {
      const img = document.createElement('img'); img.src = u; img.alt = 'Foto vom ' + zeit(f.aufgenommenAm); img.tabIndex = 0;
      const gross = () => { $('#bildGross').src = u; $('#bildDlg').showModal(); };
      img.onclick = gross; img.onkeydown = e => e.key === 'Enter' && gross();
      $('#fotos').append(img);
    }).catch(() => { });
  }

  // Aktionen je Status und Rolle
  const knoepfe = [];
  const vierAugen = selbst ? ' title="Vier-Augen-Prinzip: selbst angelegt"' : '';
  if (entscheiden) {
    knoepfe.push(`<button class="gruen" data-s="FREIGEGEBEN" ${selbst || !a.projekt ? 'disabled' : ''}${vierAugen}>✓ Freigeben</button>`);
    if (a.status === 'ANGEFORDERT') knoepfe.push(`<button data-s="RUECKFRAGE" ${selbst ? 'disabled' : ''}${vierAugen}>? Rückfrage</button>`);
    knoepfe.push(`<button class="rot" data-s="ABGELEHNT" ${selbst ? 'disabled' : ''}${vierAugen}>✕ Ablehnen</button>`);
  }
  if (Sitzung.hat('BUERO') && ['ANGEFORDERT', 'RUECKFRAGE', 'FREIGEGEBEN', 'GEPACKT'].includes(a.status))
    knoepfe.push(`<button class="rot" data-s="STORNIERT">⊘ Stornieren</button>`);
  if (Sitzung.hat('BUERO', 'GF') && a.status === 'GELIEFERT') knoepfe.push(`<button class="primaer" data-s="ABGESCHLOSSEN">■ Abschließen</button>`);
  $('#aktionen').innerHTML = knoepfe.join('');
  if (selbst && entscheiden) meldung('#aktionMeldung', 'Vier-Augen-Prinzip: Diese Anforderung haben Sie selbst angelegt oder erfasst – entscheiden muss jemand anderes.', 'info');
  else if (entscheiden && !a.projekt) meldung('#aktionMeldung', 'Freigeben ist möglich, sobald ein Projekt gewählt ist.', 'info');

  $('#dProjekt')?.addEventListener('change', () => {
    const fb = $('#aktionen [data-s="FREIGEGEBEN"]');
    if (fb) fb.disabled = selbst || !$('#dProjekt').value;
    meldung('#aktionMeldung', '');
  });
  $$('#aktionen button').forEach(b => b.addEventListener('click', () => statusSetzen(a, b.dataset.s)));
  $('#nSenden')?.addEventListener('click', async () => {
    const text = $('#nText').value.trim();
    if (!text) return meldung('#aktionMeldung', 'Bitte einen Text eingeben.');
    try { await api('POST', `/anforderungen/${a.id}/nachrichten`, { text }); detailZeigen(a.id); }
    catch (f) { meldung('#aktionMeldung', f.message); }
  });
}

async function statusSetzen(a, neu) {
  const projektId = $('#dProjekt')?.value ? Number($('#dProjekt').value) : null;
  let kommentar = null;
  const brauchtText = { RUECKFRAGE: 'Ihre Rückfrage an den Monteur', ABGELEHNT: 'Begründung (sieht der Monteur)', STORNIERT: 'Begründung der Stornierung' }[neu];
  if (brauchtText) {
    const ok = await dialog(`${STATUS[neu].symbol} ${STATUS[neu].text} – Anforderung ${a.nr}`,
      `<label for="dlgKommentar">${brauchtText}</label><textarea id="dlgKommentar" maxlength="500" required></textarea>
       ${neu === 'STORNIERT' ? '<p class="klein">Stornieren löscht nichts; der Verlauf bleibt erhalten.</p>' : ''}`,
      () => $('#dlgKommentar').value.trim() ? null : 'Bitte einen Text eingeben.');
    if (!ok) return;
    kommentar = $('#dlgKommentar').value.trim();
  }
  try {
    await api('POST', `/anforderungen/${a.id}/status`, { neuerStatus: neu, version: a.version, kommentar, projektId });
    meldung('#aktionMeldung', `Anforderung ${a.nr}: ${STATUS[neu].text}.`, 'ok');
    const bleibt = location.hash !== '#eingang' || ['ANGEFORDERT', 'RUECKFRAGE', 'GELIEFERT'].includes(neu);
    if (!bleibt) zustand.gewaehlt = null;
    await listeSeite(location.hash !== '#alle');
    if (!bleibt) meldung('#listeMeldung', `Anforderung ${a.nr}: ${STATUS[neu].text}.`, 'ok');
  } catch (f) {
    meldung('#aktionMeldung', f.message);
    if (f.code === 'VERSION') setTimeout(() => detailZeigen(a.id), 1500);
  }
}

// ---------------------------------------------------------------- Für Monteur erfassen
async function erfassenSeite() {
  const [monteure, art] = await Promise.all([api('GET', '/benutzer?rolle=MONTEUR'), api('GET', '/artikel')]);
  inhalt.innerHTML = `
    <h1>Anforderung für einen Monteur erfassen</h1>
    <p class="klein">Zum Beispiel nach einem Anruf. Die Anforderung erscheint mit dem Vermerk »erfasst vom Büro«; freigeben muss eine andere Person (Vier-Augen-Prinzip).</p>
    <form id="ef" class="karte" novalidate>
      <div class="raster">
        <div><label for="eMonteur">Monteur *</label><select id="eMonteur"><option value="">– wählen –</option>${monteure.map(m => `<option value="${m.id}">${esc(m.name)}</option>`).join('')}</select></div>
        <div><label for="eProjekt">Projekt</label><select id="eProjekt"><option value="">– später –</option>${zustand.projekte.map(p => `<option value="${p.id}">${esc(p.projektNr)} ${esc(p.baustelleOrt)}</option>`).join('')}</select></div>
        <div><label for="eBis">Benötigt bis</label><input id="eBis" type="date"></div>
        <div><label for="eDring">Dringlichkeit</label><select id="eDring"><option value="NORMAL">normal</option><option value="EILIG">⚡ eilig</option></select></div>
      </div>
      <h3>Positionen</h3>
      <datalist id="artListe">${art.artikel.map(x => `<option value="${esc(x.artikelNr)} · ${esc(x.bezeichnung)}">`).join('')}</datalist>
      <table id="ePos"><thead><tr><th>Artikel (Nr. oder Name) oder Freitext</th><th style="width:9rem">Menge</th><th></th></tr></thead><tbody></tbody></table>
      <button type="button" id="ePlus" style="margin-top:.5rem">+ Position</button>
      <label for="eBem" style="margin-top:.8rem">Bemerkung</label><textarea id="eBem" maxlength="500"></textarea>
      <div id="eMeldung"></div>
      <div class="knoepfe"><button class="primaer" type="submit">Anforderung anlegen</button></div>
    </form>`;
  const zeile = () => {
    const tr = document.createElement('tr');
    tr.innerHTML = `<td><input list="artListe" class="pArt" style="width:100%" aria-label="Artikel"></td>
      <td><input type="number" class="pMenge" min="0.01" step="any" value="1" style="width:100%" aria-label="Menge"></td>
      <td><button type="button" class="rot" aria-label="Position entfernen">✕</button></td>`;
    $('button', tr).onclick = () => tr.remove();
    $('#ePos tbody').append(tr); $('.pArt', tr).focus();
  };
  $('#ePlus').onclick = zeile; zeile();
  $('#ef').onsubmit = async e => {
    e.preventDefault();
    const monteur = Number($('#eMonteur').value);
    if (!monteur) return meldung('#eMeldung', 'Bitte den Monteur auswählen.');
    const positionen = [];
    for (const tr of $$('#ePos tbody tr')) {
      const text = $('.pArt', tr).value.trim(); const menge = Number($('.pMenge', tr).value);
      if (!text) continue;
      if (!(menge > 0)) return meldung('#eMeldung', 'Jede Menge muss größer als 0 sein.');
      const nr = text.split(' · ')[0];
      const a = art.artikel.find(x => x.artikelNr === nr || x.bezeichnung.toLowerCase() === text.toLowerCase());
      positionen.push(a ? { artikelId: a.id, menge } : { freitext: text, menge });
    }
    if (!positionen.length) return meldung('#eMeldung', 'Mindestens eine Position eintragen.');
    try {
      const r = await api('PUT', '/anforderungen/' + uuid(), {
        angefordertVon: monteur, projektId: Number($('#eProjekt').value) || null, benoetigtBis: $('#eBis').value || null,
        dringlichkeit: $('#eDring').value, bemerkung: $('#eBem').value, positionen,
      });
      meldung('#eMeldung', `Anforderung ${r.nr} angelegt.`, 'ok');
      $('#ef').reset(); $('#ePos tbody').innerHTML = ''; zeile();
    } catch (f) { meldung('#eMeldung', f.message); }
  };
}

// ---------------------------------------------------------------- Stammdaten
async function stammdatenSeite() {
  const darf = Sitzung.hat('BUERO');
  const [art, orte, ks, prj] = await Promise.all([api('GET', '/artikel'), api('GET', '/lagerorte'), api('GET', '/kostenstellen'), api('GET', '/projekte?alle=true')]);
  inhalt.innerHTML = `
    <h1>Stammdaten</h1>
    <div id="sMeldung"></div>
    <h2>Projekte</h2>
    <div class="karte" style="padding:0"><table><thead><tr><th>Nr.</th><th>Bezeichnung</th><th>Baustelle</th><th>Kostenstelle</th><th>Status</th>${darf ? '<th></th>' : ''}</tr></thead><tbody>
      ${prj.map(p => `<tr><td>${esc(p.projektNr)}</td><td>${esc(p.bezeichnung)}</td><td>${esc(p.baustelleOrt)}</td><td>${esc(p.kostenstelle)}</td>
        <td>${p.aktiv ? 'aktiv' : 'abgeschlossen'}</td>${darf ? `<td><button data-prj="${p.id}" data-aktiv="${p.aktiv}">${p.aktiv ? 'Abschließen' : 'Reaktivieren'}</button></td>` : ''}</tr>`).join('')}
    </tbody></table></div>
    ${darf ? `<form id="pf" class="karte" style="margin-top:.6rem" novalidate><h3 style="margin-top:0">Neues Projekt</h3><div class="raster">
      <div><label for="pNr">Projektnr. *</label><input id="pNr" placeholder="P-2026-040"></div>
      <div><label for="pBez">Bezeichnung *</label><input id="pBez"></div>
      <div><label for="pOrt">Baustellenort * (kein Kundenname)</label><input id="pOrt"></div>
      <div><label for="pKs">Kostenstelle *</label><select id="pKs">${ks.map(k => `<option value="${k.id}">${esc(k.nummer)} ${esc(k.bezeichnung)}</option>`).join('')}</select></div>
      </div><div class="knoepfe"><button class="primaer">Projekt anlegen</button></div></form>` : ''}

    <h2>Artikel (${art.artikel.length})</h2>
    <div class="filter"><div><label for="aSuche">Suche</label><input id="aSuche" type="search"></div></div>
    <div class="karte" style="padding:0;max-height:50vh;overflow:auto"><table id="aTab"><thead><tr><th>Nr.</th><th>Bezeichnung</th><th>Typ</th><th>Einheit</th><th>Lagerort</th><th class="zahl">Mindestbest.</th><th class="zahl">Preis</th>${darf ? '<th></th>' : ''}</tr></thead><tbody></tbody></table></div>
    ${darf ? `
    <form id="af" class="karte" style="margin-top:.6rem" novalidate><h3 style="margin-top:0" id="afTitel">Neuer Artikel</h3><input type="hidden" id="aId"><div class="raster">
      <div><label for="aNr">Artikelnr. *</label><input id="aNr"></div>
      <div><label for="aBez">Bezeichnung *</label><input id="aBez"></div>
      <div><label for="aTyp">Typ</label><select id="aTyp"><option>MATERIAL</option><option>WERKZEUG</option></select></div>
      <div><label for="aEinh">Einheit *</label><input id="aEinh" value="Stk"></div>
      <div><label for="aOrt">Lagerort</label><select id="aOrt"><option value="">–</option>${orte.map(o => `<option value="${o.id}">${esc(o.bezeichnung)}</option>`).join('')}</select></div>
      <div><label for="aMin">Mindestbestand</label><input id="aMin" type="number" min="0" step="any"></div>
      <div><label for="aPreis">Einzelpreis €</label><input id="aPreis" type="number" min="0" step="0.01"></div>
      </div><div class="knoepfe"><button class="primaer">Speichern</button><button type="button" id="aNeu">Neu</button></div></form>
    <div class="karte" style="margin-top:.6rem"><h3 style="margin-top:0">CSV-Import (Excel-Werkzeugliste)</h3>
      <p class="klein">Spalten mit Überschrift, Trennzeichen ; – <code>artikel_nr;bezeichnung;typ;einheit;lagerort;mindestbestand;einzelpreis</code>. Doppelte Artikelnummern werden abgewiesen, unbekannte Lagerorte angelegt.</p>
      <input type="file" id="csv" accept=".csv,text/csv"> <button type="button" id="csvLos">Importieren</button><div id="csvErgebnis"></div></div>` : ''}`;

  const zeichnen = () => {
    const s = $('#aSuche').value.toLowerCase();
    $('#aTab tbody').innerHTML = art.artikel.filter(a => !s || a.bezeichnung.toLowerCase().includes(s) || a.artikelNr.toLowerCase().includes(s)).map(a => `
      <tr><td>${esc(a.artikelNr)}</td><td>${esc(a.bezeichnung)}</td><td>${a.typ === 'WERKZEUG' ? 'Werkzeug' : 'Material'}</td><td>${esc(a.einheit)}</td>
      <td class="klein">${esc(a.lagerort || '–')}</td><td class="zahl">${zahl(a.mindestbestand)}</td><td class="zahl">${euro(a.einzelpreis)}</td>
      ${darf ? `<td><button data-art="${a.id}">Bearbeiten</button></td>` : ''}</tr>`).join('');
    $$('[data-art]').forEach(b => b.onclick = () => {
      const a = art.artikel.find(x => x.id == b.dataset.art);
      $('#afTitel').textContent = 'Artikel bearbeiten: ' + a.artikelNr;
      $('#aId').value = a.id; $('#aNr').value = a.artikelNr; $('#aBez').value = a.bezeichnung; $('#aTyp').value = a.typ;
      $('#aEinh').value = a.einheit; $('#aOrt').value = a.lagerortId || ''; $('#aMin').value = a.mindestbestand ?? ''; $('#aPreis').value = a.einzelpreis ?? '';
      $('#aNr').focus();
    });
  };
  $('#aSuche').oninput = zeichnen; zeichnen();
  if (!darf) return;

  $$('[data-prj]').forEach(b => b.onclick = async () => {
    try { await api('PUT', '/projekte/' + b.dataset.prj, { aktiv: b.dataset.aktiv !== 'true' }); zustand.projekte = await api('GET', '/projekte'); stammdatenSeite(); }
    catch (f) { meldung('#sMeldung', f.message); }
  });
  $('#pf').onsubmit = async e => {
    e.preventDefault();
    try {
      await api('POST', '/projekte', { projektNr: $('#pNr').value, bezeichnung: $('#pBez').value, baustelleOrt: $('#pOrt').value, kostenstelleId: Number($('#pKs').value) });
      zustand.projekte = await api('GET', '/projekte'); await stammdatenSeite(); meldung('#sMeldung', 'Projekt angelegt.', 'ok');
    } catch (f) { meldung('#sMeldung', f.message); }
  };
  $('#aNeu').onclick = () => { $('#af').reset(); $('#aId').value = ''; $('#afTitel').textContent = 'Neuer Artikel'; };
  $('#af').onsubmit = async e => {
    e.preventDefault();
    const n = v => v === '' ? null : Number(v);
    const body = { artikelNr: $('#aNr').value, bezeichnung: $('#aBez').value, typ: $('#aTyp').value, einheit: $('#aEinh').value,
      lagerortId: n($('#aOrt').value), mindestbestand: n($('#aMin').value), einzelpreis: n($('#aPreis').value) };
    try {
      if ($('#aId').value) await api('PUT', '/artikel/' + $('#aId').value, body); else await api('POST', '/artikel', body);
      await stammdatenSeite(); meldung('#sMeldung', 'Artikel gespeichert.', 'ok');
    } catch (f) { meldung('#sMeldung', f.message); }
  };
  $('#csvLos').onclick = async () => {
    const datei = $('#csv').files[0];
    if (!datei) return meldung('#csvErgebnis', 'Bitte eine CSV-Datei wählen.');
    const fd = new FormData(); fd.append('datei', datei);
    try {
      const r = await api('POST', '/artikel/import', fd);
      $('#csvErgebnis').innerHTML = `<div class="meldung ${r.abgewiesen ? 'info' : 'ok'}">${r.importiert} importiert, ${r.abgewiesen} abgewiesen.
        ${r.fehler.map(f => `<br>Zeile ${f.zeile}: ${esc(f.text)}`).join('')}</div>`;
      const neu = await api('GET', '/artikel'); art.artikel = neu.artikel; zeichnen();
    } catch (f) { meldung('#csvErgebnis', f.message); }
  };
}

// ---------------------------------------------------------------- Bestand
async function bestandSeite() {
  const daten = await api('GET', '/bestand');
  inhalt.innerHTML = `<h1>Bestand</h1><p class="klein">Bestand = Summe aller Buchungen (Zugang, Abgang beim Packen).</p>
    <div class="karte" style="padding:0"><table><thead><tr><th>Nr.</th><th>Artikel</th><th>Lagerort</th><th class="zahl">Bestand</th><th class="zahl">Mindestbestand</th><th></th></tr></thead><tbody>
    ${daten.map(b => `<tr><td>${esc(b.artikelNr)}</td><td>${esc(b.bezeichnung)}</td><td class="klein">${esc(b.lagerort || '–')}</td>
      <td class="zahl">${zahl(b.bestand)} ${esc(b.einheit)}</td><td class="zahl">${zahl(b.mindestbestand)}</td>
      <td>${b.unterMindestbestand ? '<span class="status" style="color:#b3261e">⚠ nachbestellen</span>' : ''}</td></tr>`).join('')}</tbody></table></div>`;
}

// ---------------------------------------------------------------- Berichte
async function berichteSeite() {
  const h = new Date();
  inhalt.innerHTML = `<h1>Monatsreport je Baustelle</h1>
    <div class="filter"><div><label for="bMonat">Monat</label><input type="month" id="bMonat" value="${h.getFullYear()}-${String(h.getMonth() + 1).padStart(2, '0')}"></div>
    <button type="button" id="bPdf" class="primaer">Als PDF öffnen</button></div><div id="bMeldung"></div><div id="bTab"></div>`;
  const laden = async () => {
    const [j, m] = $('#bMonat').value.split('-');
    try {
      const r = await api('GET', `/berichte/monat?jahr=${j}&monat=${Number(m)}&format=json`);
      $('#bTab').innerHTML = `<div class="karte" style="padding:0"><table><thead><tr><th>Projekt</th><th>Baustelle</th><th>KSt</th><th class="zahl">Anforderungen</th><th class="zahl">Positionen</th><th class="zahl">offen</th><th class="zahl">geliefert</th><th class="zahl">storniert/abgelehnt</th><th class="zahl">Kosten</th></tr></thead><tbody>
        ${r.baustellen.map(z => `<tr><td>${esc(z.projektNr)}</td><td>${esc(z.ort)} ${esc(z.bezeichnung)}</td><td>${esc(z.kostenstelle)}</td><td class="zahl">${z.anforderungen}</td><td class="zahl">${z.positionen}</td><td class="zahl">${z.offen}</td><td class="zahl">${z.geliefert}</td><td class="zahl">${z.storniert}</td><td class="zahl">${euro(z.kosten)}</td></tr>`).join('') || '<tr><td colspan="9" class="leer">Keine Anforderungen in diesem Monat.</td></tr>'}
        </tbody><tfoot><tr><td colspan="3"><b>Summe ${esc(r.monatsName)}</b></td><td class="zahl"><b>${r.summe.anforderungen}</b></td><td colspan="4"></td><td class="zahl"><b>${euro(r.summe.kosten)}</b></td></tr></tfoot></table></div>`;
    } catch (f) { meldung('#bMeldung', f.message); }
  };
  $('#bMonat').onchange = laden;
  $('#bPdf').onclick = async () => {
    const [j, m] = $('#bMonat').value.split('-');
    try { const b = await api('GET', `/berichte/monat?jahr=${j}&monat=${Number(m)}`, undefined, { blob: true }); window.open(URL.createObjectURL(b)); }
    catch (f) { meldung('#bMeldung', f.message); }
  };
  laden();
}

// ---------------------------------------------------------------- Personen / PIN-Sperren
async function personenSeite(text, art) {
  const p = await api('GET', '/benutzer');
  const admin = Sitzung.hat('ADMIN');
  const amTablet = b => b.rollen.includes('MONTEUR') || b.rollen.includes('LAGER');
  inhalt.innerHTML = `<h1>Personen</h1>
    <p class="klein">Rollen kommen aus den AD-Gruppen GG_MatApp_* – Pflege nur im Active Directory. Der Server übernimmt neue Mitglieder alle 15 Minuten.
    Die PIN für das Wandtablet richtet <b>nur der Administrator</b> ein.</p>
    ${admin ? '<div class="knoepfe" style="justify-content:flex-start"><button id="peAbgleich">Jetzt aus dem AD übernehmen</button></div>' : ''}
    <div id="peMeldung"></div>
    <div class="karte" style="padding:0"><table><thead><tr><th>Name</th><th>Login</th><th>Rollen</th><th>Letzte Anmeldung</th><th>PIN (Wandtablet)</th><th></th></tr></thead><tbody>
    ${p.map(b => `<tr><td>${esc(b.name)}</td><td>${esc(b.login)}</td><td>${b.rollen.join(', ')}</td><td>${zeit(b.letzteAnmeldung)}</td>
      <td>${!b.pinGesetzt ? (amTablet(b) ? '<span class="klein">keine PIN – Profil am Tablet gesperrt</span>' : '–') : b.pinGesperrt ? '<span class="status" style="color:#b3261e">✕ gesperrt</span>' : b.pinPauseBis ? `⏸ Pause bis ${uhr(b.pinPauseBis)}` : '✓ gesetzt'}${b.pinFehlversuche ? ` <span class="klein">(${b.pinFehlversuche} Fehlversuche)</span>` : ''}</td>
      <td>${b.pinGesperrt || b.pinPauseBis || b.pinFehlversuche ? `<button data-ent="${b.id}">Entsperren</button>` : ''}
        ${admin && amTablet(b) ? `<button data-pin="${b.id}" data-name="${esc(b.name)}">${b.pinGesetzt ? 'PIN ändern' : 'PIN einrichten'}</button>` : ''}
        ${admin && b.pinGesetzt ? `<button class="rot" data-pinweg="${b.id}" data-name="${esc(b.name)}">PIN entfernen</button>` : ''}</td></tr>`).join('')}</tbody></table></div>`;
  if (text) meldung('#peMeldung', text, art || 'ok');
  $$('[data-ent]').forEach(b => b.onclick = async () => {
    try { await api('POST', `/benutzer/${b.dataset.ent}/pin-entsperren`); await personenSeite('PIN-Sperre aufgehoben.'); }
    catch (f) { meldung('#peMeldung', f.message); }
  });
  $('#peAbgleich')?.addEventListener('click', async () => {
    try { const r = await api('POST', '/benutzer/abgleichen'); await personenSeite(r.meldung); }
    catch (f) { meldung('#peMeldung', f.message); }
  });
  $$('[data-pin]').forEach(b => b.onclick = async () => {
    const ok = await dialog(`PIN für ${b.dataset.name}`,
      `<p>4–6 Ziffern, nicht 1111 oder 1234. Teilen Sie die PIN der Person persönlich mit.</p>
       <label for="dlgPin1">Neue PIN</label><input id="dlgPin1" type="password" inputmode="numeric" maxlength="6" autocomplete="new-password">
       <label for="dlgPin2">PIN wiederholen</label><input id="dlgPin2" type="password" inputmode="numeric" maxlength="6" autocomplete="new-password">`,
      () => !/^\d{4,6}$/.test($('#dlgPin1').value) ? 'Die PIN besteht aus 4 bis 6 Ziffern.'
        : $('#dlgPin1').value !== $('#dlgPin2').value ? 'Die beiden Eingaben stimmen nicht überein.' : null);
    if (!ok) return;
    try { const r = await api('PUT', `/benutzer/${b.dataset.pin}/pin`, { pin: $('#dlgPin1').value }); await personenSeite(r.meldung); }
    catch (f) { meldung('#peMeldung', f.message); }
  });
  $$('[data-pinweg]').forEach(b => b.onclick = async () => {
    if (!await dialog('PIN entfernen?', `<p>${esc(b.dataset.name)} kann sich danach am Wandtablet nicht mehr anmelden, bis eine neue PIN eingerichtet ist.</p>`)) return;
    try { const r = await api('DELETE', `/benutzer/${b.dataset.pinweg}/pin`); await personenSeite(r.meldung); }
    catch (f) { meldung('#peMeldung', f.message); }
  });
}

// ---------------------------------------------------------------- Tickets (Zugangsanfragen vom Wandtablet)
async function ticketZaehler() {
  try { const t = await api('GET', '/zugangsanfragen?offen=true'); const z = $('#zahlTickets'); z.hidden = !t.length; z.textContent = t.length; } catch { }
}

async function ticketsSeite(text) {
  const t = await api('GET', '/zugangsanfragen');
  const bereich = r => r === 'MONTEUR' ? 'Monteur' : r === 'LAGER' ? 'Lager' : '–';
  inhalt.innerHTML = `<h1>Tickets</h1>
    <p class="klein">Zugangsanfragen vom Wandtablet. So geht es weiter: Konto im AD anlegen (Skript <code>01_Konten_anlegen.ps1</code>),
    in die Gruppe GG_MatApp_Monteur oder GG_MatApp_Lager aufnehmen, unter <a href="#personen">Personen</a> übernehmen und die PIN einrichten – dann das Ticket erledigen.</p>
    <div id="tMeldung"></div>
    <div class="karte" style="padding:0"><table><thead><tr><th>Eingang</th><th>Name</th><th>Bereich</th><th>Nachricht</th><th>Gerät</th><th>Status</th><th></th></tr></thead><tbody>
    ${t.length ? t.map(z => `<tr><td>${zeit(z.erstelltAm)}</td><td><b>${esc(z.name)}</b></td><td>${bereich(z.rolleWunsch)}</td><td>${esc(z.nachricht || '')}</td><td>${esc(z.geraet || '–')}</td>
      <td>${z.status === 'OFFEN' ? '<span class="status" style="color:#8a5a00">● offen</span>'
        : `${z.status === 'ERLEDIGT' ? '✓ erledigt' : '✕ abgelehnt'} <span class="klein">${esc(z.erledigtVon || '')}, ${zeit(z.erledigtAm)}${z.antwort ? ' – ' + esc(z.antwort) : ''}</span>`}</td>
      <td>${z.status === 'OFFEN' ? `<button class="primaer" data-erl="${z.id}">Erledigt</button> <button class="rot" data-abl="${z.id}">Ablehnen</button>` : ''}</td></tr>`).join('')
      : '<tr><td colspan="7" class="klein">Keine Zugangsanfragen.</td></tr>'}</tbody></table></div>`;
  if (text) meldung('#tMeldung', text, 'ok');
  const schliessen = async (id, status) => {
    const ok = await dialog(status === 'ERLEDIGT' ? 'Ticket erledigen' : 'Ticket ablehnen',
      `<label for="dlgAntwort">Notiz (freiwillig)</label><textarea id="dlgAntwort" maxlength="500" rows="3"></textarea>`);
    if (!ok) return;
    try { await api('POST', `/zugangsanfragen/${id}/erledigen`, { status, antwort: $('#dlgAntwort').value }); ticketZaehler(); await ticketsSeite('Ticket gespeichert.'); }
    catch (f) { meldung('#tMeldung', f.message); }
  };
  $$('[data-erl]').forEach(b => b.onclick = () => schliessen(b.dataset.erl, 'ERLEDIGT'));
  $$('[data-abl]').forEach(b => b.onclick = () => schliessen(b.dataset.abl, 'ABGELEHNT'));
}

// ---------------------------------------------------------------- Geräte (Admin)
async function geraeteSeite() {
  const g = await api('GET', '/geraete');
  inhalt.innerHTML = `<h1>Geräte</h1><div id="gMeldung"></div>
    <div class="karte" style="padding:0"><table><thead><tr><th>Bezeichnung</th><th>Typ</th><th>Standort</th><th>Registriert</th><th>Letzter Kontakt</th><th>Status</th><th></th></tr></thead><tbody>
    ${g.map(x => `<tr><td>${esc(x.bezeichnung)}</td><td>${esc(x.typ)}</td><td>${esc(x.standort || '–')}</td><td>${zeit(x.registriertAm)}</td><td>${zeit(x.letzterKontakt)}</td>
      <td>${x.aktiv ? (x.registriert ? '✓ aktiv' : 'ohne Token') : '<span class="status" style="color:#b3261e">✕ gesperrt</span>'}</td>
      <td>${x.aktiv && x.registriert ? `<button class="rot" data-sperr="${x.id}">Sperren</button>` : ''} <button data-tok="${x.id}">Neuer QR-Code</button></td></tr>`).join('')}</tbody></table></div>
    <form id="gf" class="karte" style="margin-top:.6rem" novalidate><h3 style="margin-top:0">Wandtablet registrieren</h3><div class="raster">
      <div><label for="gBez">Bezeichnung *</label><input id="gBez" placeholder="Wandtablet Versand 2" maxlength="50"></div>
      <div><label for="gOrt">Standort</label><input id="gOrt" placeholder="Halle 1, Versand"></div></div>
      <div class="knoepfe"><button class="primaer">Registrieren und QR-Code anzeigen</button></div></form>
    <div id="gToken"></div>`;
  // QR-Code mit Server-Adresse + Gerätetoken; das Tablet scannt ihn beim ersten Start der App
  const tokenZeigen = r => {
    $('#gToken').innerHTML = `<div class="karte qr" style="margin-top:.6rem">
      <h3 style="margin-top:0">Wandtablet »${esc(r.bezeichnung)}« einrichten</h3>
      <ol><li>Auf dem Tablet die App installieren.</li><li>Diesen Code mit der <b>normalen Kamera-App</b> scannen und auf den Link tippen – die App öffnet sich und richtet das Gerät ein.<br><span class="klein">Alternativ in der App »QR-Code scannen« und den Code fotografieren. Bildschirm hell stellen, Code ganz ins Bild.</span></li></ol>
      <img src="${r.qrCode}" alt="QR-Code zum Einrichten des Wandtablets ${esc(r.bezeichnung)}" style="width:380px;height:380px;max-width:90vw;max-height:90vw;image-rendering:pixelated;background:#fff;padding:12px;border:1px solid #c9d1db">
      <p class="klein">Der Code wird nur jetzt angezeigt und enthält den Zugang des Geräts – nicht ausdrucken oder weitergeben.
      Ohne Kamera: in der App »Token eingeben« und diesen Text eintragen:<br>
      <code style="user-select:all;word-break:break-all">${esc(r.geraeteToken)}</code></p>
      <div class="knoepfe" style="justify-content:flex-start"><button id="qrWeg">Fertig – Code ausblenden</button></div></div>`;
    $('#qrWeg').onclick = () => $('#gToken').innerHTML = '';
    $('#gToken').scrollIntoView({ behavior: 'smooth' });
  };
  $('#gf').onsubmit = async e => {
    e.preventDefault();
    try { const r = await api('POST', '/geraete', { bezeichnung: $('#gBez').value, standort: $('#gOrt').value, typ: 'WANDTABLET' }); await geraeteSeite(); tokenZeigen(r); }
    catch (f) { meldung('#gMeldung', f.message); }
  };
  $$('[data-sperr]').forEach(b => b.onclick = async () => {
    if (!await dialog('Gerät sperren?', '<p>Alle Sitzungen dieses Geräts werden sofort ungültig (z. B. Tablet verloren).</p>')) return;
    try { await api('POST', `/geraete/${b.dataset.sperr}/sperren`); geraeteSeite(); } catch (f) { meldung('#gMeldung', f.message); }
  });
  $$('[data-tok]').forEach(b => b.onclick = async () => {
    if (!await dialog('Neuer QR-Code?', '<p>Der alte Code wird ungültig; das Gerät muss neu eingerichtet werden (QR-Code scannen).</p>')) return;
    try { const r = await api('POST', `/geraete/${b.dataset.tok}/token`); await geraeteSeite(); tokenZeigen(r); } catch (f) { meldung('#gMeldung', f.message); }
  });
}
