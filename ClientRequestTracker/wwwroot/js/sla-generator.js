/* FMS Tech Software Support SLA Generator.
 * Originally ported from "FMS SLA Generator v2/source/page.html"; redesigned as a five-step form
 * with a live document preview. The data keys, defaults and document output are unchanged, so
 * saved client files, browser drafts and sla-fill.js keep working.
 * Wrapped in an IIFE so its top-level names ($, D, ...) do not leak into the shared layout. */
(function () {
'use strict';

const $ = (s, r = document) => r.querySelector(s);
const esc = (s) => String(s ?? '').replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
const app = document.getElementById('sla-app');

// ---- field registry ------------------------------------------------------------
// Every key the Word template uses. step = where it is edited; team = FMS Tech detail kept across clients.
// All text fields are required; a blank one prints as TBC.
const F = {};
function def(step, k, label, d = '', extra = {}) { F[k] = Object.assign({ k, step, label, def: d }, extra); }

def('client', 'client_name', 'Client legal name');
def('client', 'client_short', 'Short name');
def('client', 'client_address', 'Registered address');
def('client', 'service_name', 'Software name');
def('client', 'sla_ref', 'SLA reference');
def('client', 'contract_ref', 'Contract or PO number');
def('client', 'effective_date', 'Start date');
def('client', 'term', 'Length', '12 months');
def('client', 'renewal_notice', 'Renewal notice', '30');
def('client', 'review_date', 'Next review');
def('client', 'version', 'Version', '1.0');
def('client', 'rev_date', 'Revision date');
def('client', 'rev_author', 'Prepared by', '', { team: 1 });
def('client', 'rev_desc', 'Revision note', 'First issue');

[['cmain', 'Main contact', ['name', 'role', 'email', 'phone']], ['cbackup', 'Backup contact', ['name', 'email', 'phone']]].forEach(([p, who, xs]) =>
  xs.forEach((x) => def('contacts', `${p}_${x}`, `${who} ${x === 'role' ? 'job title' : x}`)));

const SOFTWARE = [
  { n: 1, name: 'Web application', fields: [['sw_web_url', 'Web address'], ['sw_web_ver', 'Version']] },
  { n: 2, name: 'Mobile application', fields: [['sw_mob_platform', 'Platform', 'Android / iOS'], ['sw_mob_ver', 'Version']] },
  { n: 3, name: 'APIs and integrations', fields: [['sw_api', 'Which APIs or integrations']] },
  { n: 4, name: 'Background services', fields: [['sw_bg', 'For example data processing, push and alert services']] },
  { n: 5, name: 'Reports and dashboards', fields: [['sw_reports', 'Which reports', 'All standard reports']] },
];
SOFTWARE.forEach((s) => {
  def('coverage', 'sw_on' + s.n, s.name, true, { bool: 1 });
  s.fields.forEach(([k, ph, d]) => def('coverage', k, `${s.name}: ${ph.toLowerCase()}`, d || '', { sw: s.n, ph }));
});
const SERVICES = [
  ['Service desk (L1)', 'Logging calls and emails in the support log, first-line troubleshooting'],
  ['Application support (L2)', 'Application errors, data and configuration issues'],
  ['Bug fixing (L3)', 'Code fixes as hotfixes, patches or releases'],
  ['Data corrections', 'Correcting data that a defect made wrong'],
  ['Configuration support', 'Alerts, rules, thresholds and geofences'],
  ['User and access management', 'Users, roles and access rights'],
  ['Reports and data requests', 'Standard reports, data extracts and queries'],
  ['Integration and API support', 'Agreed APIs, integrations and data push services'],
  ['Mobile app and APK support', 'Mobile app issues and approved APK updates'],
  ['Release and hotfix management', 'Planning, testing and deploying fixes and releases'],
  ['Application health checks', 'Services, scheduled jobs, error logs, database performance'],
  ['Knowledge transfer', 'Short training sessions and user guides'],
];
SERVICES.forEach(([n], i) => def('coverage', 'svc_on' + (i + 1), n, true, { bool: 1 }));

const PRI = ['P1 Critical', 'P2 High', 'P3 Medium', 'P4 Low'];
const TCOLS = [['resp', 'Response'], ['upd', 'Updates'], ['rest', 'Workaround / restore'], ['res', 'Resolution'], ['cov', 'Coverage']];
const TDEF = {
  1: ['4 hours', 'Every hour', '24 hours', '5 business days', '24 × 7'],
  2: ['8 hours', 'Daily', '3 business days', '10 business days', 'Business hours'],
  3: ['2 business days', 'Every 3 business days', '10 business days', 'Next planned release', 'Business hours'],
  4: ['3 business days', 'Weekly', 'Not applicable', 'Next planned release or as agreed', 'Business hours'],
};
PRI.forEach((p, pi) => TCOLS.forEach(([c, cl], ci) => def('terms', `t_p${pi + 1}_${c}`, `${p.split(' ')[0]} ${cl.toLowerCase()}`, TDEF[pi + 1][ci], { std: 1 })));
def('terms', 'versions_supported', 'Older version supported', '(N-1)', { std: 1 });
def('terms', 'uat_days', 'UAT sign-off (business days)', '3', { std: 1 });
def('terms', 'max_downtime', 'Max downtime per release (hours)', '4', { std: 1 });
def('terms', 'freeze_notice', 'Release freeze notice (business days)', '10', { std: 1 });
def('terms', 'cr_small', 'Small change limit (hours)', '4', { std: 1 });
def('terms', 'cr_month', 'Small change hours per month', '8', { std: 1 });

[['fms_contact', 'Contact named in Parties', ['name', 'role', 'email', 'phone']], ['am', 'Account manager', ['name', 'email', 'phone']],
 ['tl', 'Support team lead', ['name', 'email', 'phone']], ['ssm', 'Support manager', ['name', 'email', 'phone']]].forEach(([p, who, xs]) =>
  xs.forEach((x) => def('team', `${p}_${x}`, `${who} ${x === 'role' ? 'job title' : x}`, p === 'fms_contact' ? ({ role: 'Account Manager', phone: '+971 2 643 6640' }[x] || '') : '', { team: 1 })));
def('team', 'support_email', 'Support email', '', { team: 1 });
def('team', 'support_phone', 'Support phone', '', { team: 1 });
def('team', 'after_hours_phone', 'After-hours P1 line', '', { team: 1 });

const STD_KEYS = Object.values(F).filter((f) => f.std).map((f) => f.k);

// ---- state -------------------------------------------------------------------
const TEAM_KEY = 'fmsSla.team.v1', DRAFT_KEY = 'fmsSla.draft.v1';
const iso = (d) => d.toISOString().slice(0, 10);
const plusYear = (v) => { const [y, m, d] = v.split('-'); return `${+y + 1}-${m}-${d}`; };
const firstWord = (s) => String(s || '').trim().split(/\s+/)[0] || '';
let D = {};
let termsMode = 'standard';   // UI state only: 'standard' shows the approved values read-only
let reviewAuto = true;        // next review date follows the start date until edited by hand
let detailsOpen = false;      // "Document details" block on step 1

// Stored in the database (see SlaGeneratorController): FMS Tech people, the shared team details, saved clients.
let MEMBERS = [];             // [{ id, name, jobTitle, email, phone }]
let CLIENTS = [];             // [{ id, clientName, shortName, updatedDate, updatedBy }]
let TEAM_DB = null;           // shared team details, { formKey: value }, or null before anyone saved them
let currentClientId = null;   // saved client the form was opened from or last saved as
let dirty = false;            // form changed since it was opened or saved
let lastTeamSent = '';        // last team payload saved, so closing the drawer unchanged sends nothing
// rev_author ("Prepared by") is per person, so it stays in this browser and is not shared.
const TEAM_FIELDS = Object.values(F).filter((f) => f.team && f.k !== 'rev_author').map((f) => f.k);
// Drawer roles that name a person. jobTitle: the role's job title field, if it has one.
const ROLES = [
  { p: 'fms_contact', h: 'Contact named in Parties (section 2)', jobTitle: 'fms_contact_role' },
  { p: 'am', h: 'Account manager' }, { p: 'tl', h: 'Support team lead' }, { p: 'ssm', h: 'Support manager' },
];

function defaults() {
  const d = {};
  Object.values(F).forEach((f) => { d[f.k] = f.def; });
  d.rev_date = iso(new Date());
  d.wording = {};
  return d;
}
// wording: this client's changes to the template text, { paragraphIndex: { from, to } }. See prepareDocument.
function data() { const o = {}; Object.keys(F).forEach((k) => { o[k] = D[k]; }); o.wording = D.wording || {}; return o; }
function save() {
  dirty = true;
  localStorage.setItem(DRAFT_KEY, JSON.stringify(data()));
  const team = {}; Object.values(F).filter((f) => f.team).forEach((f) => { team[f.k] = D[f.k]; });
  localStorage.setItem(TEAM_KEY, JSON.stringify(team));
}
const DATE_KEYS = ['effective_date', 'review_date', 'rev_date'];
const isDate = (v) => /^\d{4}-\d{2}-\d{2}$/.test(v) && !isNaN(new Date(v));
// Files and saved clients can hold anything. One value of the wrong type would stop the page,
// and the draft in localStorage would bring the error back after every reload.
function cleanData(d) {
  Object.values(F).forEach(({ k, bool, def: standard }) => {
    const v = d[k];
    if (bool) { d[k] = typeof v === 'boolean' ? v : standard; return; }
    d[k] = typeof v === 'string' || typeof v === 'number' ? String(v) : '';
    if (DATE_KEYS.includes(k) && !isDate(d[k])) d[k] = '';
  });
  const w = d.wording && typeof d.wording === 'object' && !Array.isArray(d.wording) ? d.wording : {};
  d.wording = Object.fromEntries(Object.entries(w).filter(([pid, e]) =>
    /^\d+$/.test(pid) && e && typeof e.from === 'string' && typeof e.to === 'string'));
  return d;
}
function setData(d) {
  D = cleanData(d);
  if (!String(D.rev_author || '').trim() && app.dataset.author) D.rev_author = app.dataset.author;
  // The standard P1 update interval changed from "Every 4 hours" to "Every hour" (2026-12-18). Data that used the
  // old standard terms in full moves to the new standard; terms someone customised are left as they were.
  if (D.t_p1_upd === 'Every 4 hours' && STD_KEYS.every((k) => k === 't_p1_upd' || String(D[k] ?? '') === String(F[k].def))) D.t_p1_upd = F.t_p1_upd.def;
  termsMode = STD_KEYS.every((k) => String(D[k] ?? '') === String(F[k].def)) ? 'standard' : 'custom';
  reviewAuto = !D.review_date || (D.effective_date && D.review_date === plusYear(D.effective_date));
}
function load() {
  const d = defaults();
  try { Object.assign(d, JSON.parse(localStorage.getItem(TEAM_KEY) || '{}')); } catch (e) { /* ignore a corrupt entry */ }
  try { Object.assign(d, JSON.parse(localStorage.getItem(DRAFT_KEY) || '{}')); } catch (e) { /* ignore a corrupt entry */ }
  setData(d);
}

const isBlank = (k) => !String(D[k] ?? '').trim();
function blanks(step) {
  return Object.values(F).filter((f) => {
    if (f.step !== step || f.bool) return false;
    if (f.sw) return D['sw_on' + f.sw] && isBlank(f.k);
    return isBlank(f.k);
  }).map((f) => f.k);
}

// ---- builders ------------------------------------------------------------------
function field(k, label, opt = {}) {
  const f = F[k];
  const hint = opt.hint ? `<span class="hint">${opt.hint}</span>` : '';
  const list = opt.list ? ` list="${opt.list}"` : '';
  const ph = opt.ph || f.ph;
  return `<label class="f${opt.wide ? ' wide' : ''}"><span>${label || f.label}</span>` +
    `<input type="${opt.type || 'text'}" data-k="${k}" value="${esc(D[k])}"${ph ? ` placeholder="${esc(ph)}"` : ''}${list}>${hint}</label>`;
}
const sw = (k) => `<span class="switch"><input type="checkbox" data-k="${k}"${D[k] ? ' checked' : ''}><span></span></span>`;

// ---- steps ---------------------------------------------------------------------
const STEPS = [
  { id: 'client', title: 'Client', render: () => `
    <h2>Who is the agreement with?</h2>
    <p class="lead">These details go on the cover page and in the header of every page.</p>
    <div class="group"><div class="fields">
      ${field('client_name', null, { wide: true, ph: 'As written on the contract, for example ABC Distribution LLC' })}
      ${field('client_short', null, { hint: 'Used in the page header and the file name' })}
      ${field('service_name', null, { ph: 'Vehicle Tracking System (VTS)' })}
      ${field('client_address', null, { wide: true })}
    </div></div>
    <div class="group"><h3>Agreement</h3><div class="fields">
      ${field('sla_ref', null, { ph: 'FMS-SLA-2026-014' })}
      ${field('contract_ref', null, { ph: 'PO 4500012345' })}
      ${field('effective_date', 'Starts on', { type: 'date' })}
      ${field('term', null, { list: 'slaTerms' })}
    </div><datalist id="slaTerms"><option value="12 months"><option value="24 months"><option value="36 months"></datalist></div>
    <details class="more" id="docDetails"${detailsOpen || blanks('client').some((k) => ['review_date', 'renewal_notice', 'version', 'rev_date', 'rev_author', 'rev_desc'].includes(k)) ? ' open' : ''}>
      <summary>Document details <small>version ${esc(D.version || '?')}, ${esc((D.rev_desc || '').toLowerCase() || 'no revision note')}, prepared by ${esc(D.rev_author || '?')}</small></summary>
      <div class="fields">
        ${field('review_date', null, { type: 'date', hint: 'Set to one year after the start date unless you change it' })}
        ${field('renewal_notice', 'Renewal notice (days)')}
        ${field('version')}
        ${field('rev_date', null, { type: 'date' })}
        ${field('rev_author', null, { hint: 'Remembered for your next SLA' })}
        ${field('rev_desc')}
      </div>
    </details>` },

  { id: 'contacts', title: 'Contacts', render: () => `
    <h2>Who do we talk to at ${esc(D.client_short || 'the client')}?</h2>
    <p class="lead">The main contact appears in Parties, the distribution list and key contacts.</p>
    <div class="group"><h3>Main contact</h3><div class="fields">
      ${field('cmain_name', 'Name')}${field('cmain_role', 'Job title')}${field('cmain_email', 'Email', { type: 'email' })}${field('cmain_phone', 'Phone')}
    </div></div>
    <div class="group"><h3>Backup contact</h3><div class="fields">
      ${field('cbackup_name', 'Name')}${field('cbackup_email', 'Email', { type: 'email' })}${field('cbackup_phone', 'Phone')}
    </div></div>` },

  { id: 'coverage', title: "What's covered", render: () => `
    <h2>What does the agreement cover?</h2>
    <p class="lead">Switch off anything the client does not use. Switched-off items are left out of sections 2.2 and 4, and the rest keep their order.</p>
    <div class="group"><h3>Software</h3><div class="toggle-list">
      ${SOFTWARE.map((s) => `<div class="trow${D['sw_on' + s.n] ? '' : ' off'}">${sw('sw_on' + s.n)}
        <div><div class="name">${s.name}</div><div class="inline">${s.fields.map(([k, ph]) =>
          `<input type="text" data-k="${k}" value="${esc(D[k])}" placeholder="${esc(ph)}" aria-label="${esc(F[k].label)}">`).join('')}</div></div></div>`).join('')}
    </div></div>
    <div class="group"><h3>Support services <button class="sbtn link" type="button" id="allSvc">Switch all on</button></h3>
      <div class="toggle-list svc-grid">
        ${SERVICES.map(([n, d], i) => `<label class="trow${D['svc_on' + (i + 1)] ? '' : ' off'}">${sw('svc_on' + (i + 1))}<div><div class="name">${n}</div><div class="desc">${d}</div></div></label>`).join('')}
      </div>
    </div>` },

  { id: 'terms', title: 'Service terms', render: () => {
    const custom = termsMode === 'custom';
    return `
    <h2>Which service levels apply?</h2>
    <p class="lead">Most clients get the FMS Tech standard. Change it only when the signed contract says something different.</p>
    <div class="choice" role="radiogroup" aria-label="Service levels">
      <label><input type="radio" name="slaTerms" data-mode="standard"${custom ? '' : ' checked'}><span><b>FMS Tech standard</b><small>Approved response, resolution and release rules</small></span></label>
      <label><input type="radio" name="slaTerms" data-mode="custom"${custom ? ' checked' : ''}><span><b>Custom for this client</b><small>Edit the targets and release rules</small></span></label>
    </div>
    <div class="group"><h3>Response and resolution targets <small>section 7.1</small></h3>
      <div class="table-scroll"><table class="terms"><tr><th>Priority</th>${TCOLS.map((c) => `<th>${c[1]}</th>`).join('')}</tr>
      ${PRI.map((p, pi) => `<tr><td>${p}</td>${TCOLS.map(([c]) => {
        const k = `t_p${pi + 1}_${c}`;
        return `<td>${custom ? `<input type="text" data-k="${k}" value="${esc(D[k])}" aria-label="${esc(F[k].label)}">` : (esc(D[k]) || '<span class="tbc">TBC</span>')}</td>`;
      }).join('')}</tr>`).join('')}</table></div>
    </div>
    ${custom ? `<div class="group"><h3>Releases and changes <small>sections 2.2, 12 and 13</small></h3><div class="fields">
      ${field('versions_supported')}${field('uat_days')}${field('max_downtime')}${field('freeze_notice')}${field('cr_small')}${field('cr_month')}
    </div></div>` : ''}`;
  } },

  { id: 'review', title: 'Review', render: () => {
    const rows = STEPS.slice(0, 4).map((s, i) => {
      const b = blanks(s.id);
      return b.length
        ? `<li class="warn"><span class="mark" aria-hidden="true">!</span><span class="txt">${s.title}: ${b.length} blank<small>${b.map((k) => esc(F[k].label)).join(', ')}</small></span><button type="button" class="sbtn" data-go="${i}" data-focus="${b[0]}">Fix</button></li>`
        : `<li class="ok"><span class="mark" aria-hidden="true">✓</span><span class="txt">${s.title}: complete</span><button type="button" class="sbtn link" data-go="${i}">Edit</button></li>`;
    });
    const tb = blanks('team');
    rows.push(tb.length
      ? `<li class="warn"><span class="mark" aria-hidden="true">!</span><span class="txt">FMS Tech team details: ${tb.length} blank<small>${tb.map((k) => esc(F[k].label)).join(', ')}</small></span><button type="button" class="sbtn" data-team>Fix</button></li>`
      : `<li class="ok"><span class="mark" aria-hidden="true">✓</span><span class="txt">FMS Tech team details: complete<small>${esc(D.am_name)}, ${esc(D.support_email)}</small></span><button type="button" class="sbtn link" data-team>Edit</button></li>`);
    const total = STEPS.slice(0, 4).reduce((n, s) => n + blanks(s.id).length, 0) + tb.length;
    const changes = Object.entries(D.wording || {});
    rows.push(changes.length
      ? `<li class="warn"><span class="mark" aria-hidden="true">✎</span><span class="txt">Wording: changed in ${changes.length} place${changes.length > 1 ? 's' : ''}<small>Different from the FMS Tech standard. Check the changes below before sending.</small></span><button type="button" class="sbtn" data-undo-all>Undo all</button></li>`
      : `<li class="ok"><span class="mark" aria-hidden="true">✓</span><span class="txt">Wording: FMS Tech standard<small>To change it, switch on "Edit wording" above the preview.</small></span><button type="button" class="sbtn link" data-edit-wording>Edit wording</button></li>`);
    const changeList = changes.length ? `<div class="group"><h3>Wording changes</h3><ul class="change-list">${changes.map(([pid, w]) => `
      <li${wordingStale.includes(pid) ? ' class="stale"' : ''}>
        <div class="diff">${wordingStale.includes(pid) ? '<b>Not applied: the template has changed since this edit. Undo it and edit again.</b>' : ''}
          <del>${esc(readable(w.from))}</del><ins>${esc(readable(w.to)) || '<i>(paragraph emptied)</i>'}</ins></div>
        <span class="acts"><button type="button" class="sbtn link" data-show-pid="${esc(pid)}">Show</button><button type="button" class="sbtn" data-undo="${esc(pid)}">Undo</button></span>
      </li>`).join('')}</ul></div>` : '';
    return `<h2>Check and download</h2>
      <p class="lead">Read the preview on the right. Anything still blank prints as TBC, so you can send a draft and finish it later.</p>
      <ul class="check-list">${rows.join('')}</ul>${changeList}
      <div class="gen-box"><button type="button" class="sbtn primary" id="btnGen">Download Word document</button>
      <p>${total ? `${total} blank field${total > 1 ? 's' : ''} will print as TBC.` : 'Everything is filled in.'} File name: <b>${esc(fileName())}</b></p></div>`;
  } },
];

// ---- preview -------------------------------------------------------------------
// The preview is the real document: it runs the same fill as "Download Word document" (buildDocx)
// and draws the resulting .docx with docx-preview. Text, tables and section numbers match the
// download exactly. Line and page breaks can differ slightly, because the browser lays out the text, not Word.
const MONTHS = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December'];
function longDate(v) { if (!v) return ''; const [y, m, d] = v.split('-'); return `${d} ${MONTHS[+m - 1]} ${y}`; }
function shortDate(v) { if (!v) return ''; const [y, m, d] = v.split('-'); return `${d}-${MONTHS[+m - 1].slice(0, 3)}-${y}`; }

// Heading text each step scrolls the preview to. No section numbers: they change when service credits are left out.
const STEP_HEADING = { contacts: 'Parties and Term', coverage: 'Software Covered', terms: 'Service Level Targets' };
let previewSeq = 0, previewTimer = null, previewKey = null, previewShown = false;

// The small label under the preview title. kind sets its colour: todo, done or field.
function setPaperState(text, kind = '') {
  const s = $('#paperState'); s.textContent = text; s.dataset.kind = kind;
  // While something is TBC the badge is a button: each click jumps to the next TBC (see nextTbc).
  const go = kind === 'todo' || kind === 'tbc';
  s.tabIndex = go ? 0 : -1;
  if (go) { s.setAttribute('role', 'button'); s.title = 'Go to the next TBC in the document'; }
  else { s.removeAttribute('role'); s.removeAttribute('title'); }
}

// Steps through the TBC marks in document order, wrapping at the end. Reset on each new preview.
let tbcIdx = -1;
function nextTbc() {
  const paper = $('#paper');
  // Same set markTbc counts: body only, and only marks that are drawn.
  const marks = [...paper.querySelectorAll('mark.tbc')].filter((m) => !m.closest('header, footer') && m.getClientRects().length);
  if (!marks.length) return;
  paper.querySelectorAll('mark.tbc.cur').forEach((m) => m.classList.remove('cur'));
  tbcIdx = (tbcIdx + 1) % marks.length;
  const m = marks[tbcIdx];
  m.classList.add('cur');
  const f = m.closest('.sla-f'), k = f && TAG_KEY[f.dataset.tag];
  setPaperState(`TBC ${tbcIdx + 1} of ${marks.length}${k ? ': ' + F[k].label : ''}`, 'tbc');
  const pr = paper.getBoundingClientRect(), r = m.getBoundingClientRect();
  paper.scrollTo({
    top: Math.max(0, paper.scrollTop + r.top - pr.top - paper.clientHeight / 3),
    left: Math.max(0, paper.scrollLeft + r.left - pr.left - paper.clientWidth / 2),
    behavior: reduceMotion.matches ? 'auto' : 'smooth',
  });
}
$('#paperState').addEventListener('click', () => { if (/^(todo|tbc)$/.test($('#paperState').dataset.kind)) nextTbc(); });
$('#paperState').addEventListener('keydown', (e) => {
  if ((e.key === 'Enter' || e.key === ' ') && /^(todo|tbc)$/.test($('#paperState').dataset.kind)) { e.preventDefault(); nextTbc(); }
});

function schedulePreview(delay = 400) { clearTimeout(previewTimer); previewTimer = setTimeout(renderPreview, delay); }

async function renderPreview() {
  // Never swap the preview under someone who is typing in it; try again once they leave the paragraph.
  if (isEditingText()) { schedulePreview(600); return; }
  const key = JSON.stringify(data());
  if (key === previewKey) return;
  const seq = ++previewSeq;
  const paper = $('#paper');
  setPaperState('Updating…');
  try {
    const zip = await buildDocx(true);
    const buf = await zip.generateAsync({ type: 'arraybuffer', compression: 'STORE' });
    if (seq !== previewSeq) return;               // a newer edit has started its own render
    const doc = document.createElement('div');
    doc.className = 'paper-doc';
    // Render off-page first, then swap, so the preview never flashes empty while typing.
    await docx.renderAsync(buf, doc, null, { className: 'sla-docx', inWrapper: true, breakPages: true, ignoreLastRenderedPageBreak: false, useBase64URL: true });
    if (seq !== previewSeq) return;
    // docx-preview ignores "Different first page" (w:titlePg). With no first-page header/footer defined,
    // Word shows none on the cover, so hide them on the first page to match.
    const xml = await zip.file('word/document.xml').async('string');
    const sect = xml.slice(xml.lastIndexOf('<w:sectPr'));
    if (/<w:titlePg\s*\/>/.test(sect) && !/w:type="first"/.test(sect)) {
      const p1 = doc.querySelector('section.sla-docx'); if (p1) p1.classList.add('first-page-blank');
    }
    applyShapeFills(doc, xml);
    tagParagraphs(doc);
    tagFields(doc);
    tbcCount = markTbc(doc);
    tbcIdx = -1;
    if (isEditingText()) { schedulePreview(600); return; }
    const keep = paper.scrollTop;
    paper.replaceChildren(doc);
    fitPaper();
    applyEditable();
    previewKey = key;
    // While a field is being edited, follow it; otherwise stay where the reader was.
    if (activeKey) showField(activeKey, true);
    else if (previewShown) { paper.scrollTop = keep; showField(null); }
    else { scrollPaper(); showField(null); }
    previewShown = true;
  } catch (err) {
    if (seq !== previewSeq) return;
    console.error(err);
    previewKey = null;
    setPaperState('');
    paper.innerHTML = `<p class="paper-msg">The preview could not be shown: ${esc(err.message)}. Reload the page to try again.</p>`;
  }
}

// Highlights every "TBC" the fill printed for a blank field, and returns how many there are.
function markTbc(root) {
  const walker = document.createTreeWalker(root, NodeFilter.SHOW_TEXT, { acceptNode: (n) => (n.nodeValue.includes('TBC') ? NodeFilter.FILTER_ACCEPT : NodeFilter.FILTER_REJECT) });
  const nodes = []; while (walker.nextNode()) nodes.push(walker.currentNode);
  let count = 0;
  nodes.forEach((n) => {
    // Page headers repeat a body field (client name) on every page: highlight them, but count only the body.
    const inHead = !!n.parentElement.closest('header, footer');
    const parts = n.nodeValue.split('TBC');
    const frag = document.createDocumentFragment();
    parts.forEach((p, i) => {
      if (p) frag.appendChild(document.createTextNode(p));
      if (i < parts.length - 1) { const m = document.createElement('mark'); m.className = 'tbc'; m.textContent = 'TBC'; frag.appendChild(m); if (!inHead) count++; }
    });
    n.parentNode.replaceChild(frag, n);
  });
  return count;
}

// docx-preview draws VML text boxes (like the cover title box) without their fill colour and transparency.
// Reads fillcolor and <v:fill opacity> from each v:shape and paints them behind the matching text box,
// matched on the shape's margin-left/margin-top, which docx-preview copies into the SVG style unchanged.
function applyShapeFills(root, xml) {
  const fills = {};
  const re = /<v:shape\b([^>]*)>([\s\S]*?)<\/v:shape>/g;
  let m;
  while ((m = re.exec(xml))) {
    const attrs = m[1];
    const color = (attrs.match(/\bfillcolor="(#[0-9a-fA-F]{6})/) || [])[1];
    if (!color || /\bfilled="f"/.test(attrs)) continue;
    const pos = (attrs.match(/margin-left:[^;"]+;margin-top:[^;"]+/) || [])[0];
    if (!pos) continue;
    const op = (m[2].match(/<v:fill\b[^>]*\bopacity="([^"]+)"/) || [])[1];
    // VML opacity is a fraction, a percentage, or fixed-point with an "f" suffix (65536 = 1).
    const a = !op ? 1 : /f$/.test(op) ? parseFloat(op) / 65536 : /%$/.test(op) ? parseFloat(op) / 100 : parseFloat(op);
    const n = parseInt(color.slice(1), 16);
    fills[pos] = `rgba(${n >> 16}, ${(n >> 8) & 255}, ${n & 255}, ${Math.max(0, Math.min(1, a))})`;
  }
  root.querySelectorAll('svg').forEach((svg) => {
    if (!svg.querySelector('foreignObject')) return;
    const pos = ((svg.getAttribute('style') || '').match(/margin-left:[^;]+;margin-top:[^;]+/) || [])[0];
    if (pos && fills[pos]) svg.style.background = fills[pos];
  });
}

// Replaces the marker characters added by buildDocx(true) with <span class="sla-f" data-tag="...">,
// so each filled value in the preview can be found, highlighted and clicked.
function tagFields(root) {
  const re = /\uE000([a-z0-9_]+)\uE001([^\uE000\uE002]*)\uE002/g;
  const walker = document.createTreeWalker(root, NodeFilter.SHOW_TEXT, { acceptNode: (n) => (/[\uE000-\uE002]/.test(n.nodeValue) ? NodeFilter.FILTER_ACCEPT : NodeFilter.FILTER_REJECT) });
  const nodes = []; while (walker.nextNode()) nodes.push(walker.currentNode);
  // A marker split across two text runs cannot be paired; strip it so the text still reads correctly.
  const strip = (t) => t.replace(/\uE000[a-z0-9_]+\uE001/g, '').replace(/\uE003\d+\uE004/g, '').replace(/[\uE000-\uE004]/g, '');
  nodes.forEach((n) => {
    const s = n.nodeValue, frag = document.createDocumentFragment();
    let last = 0, m;
    re.lastIndex = 0;
    while ((m = re.exec(s))) {
      if (m.index > last) frag.appendChild(document.createTextNode(strip(s.slice(last, m.index))));
      const span = document.createElement('span');
      span.className = 'sla-f'; span.dataset.tag = m[1]; span.textContent = m[2];
      if (TAG_KEY[m[1]]) span.title = 'Edit: ' + F[TAG_KEY[m[1]]].label;
      frag.appendChild(span);
      last = re.lastIndex;
    }
    if (last < s.length) frag.appendChild(document.createTextNode(strip(s.slice(last))));
    n.parentNode.replaceChild(frag, n);
  });
}

// Template tags a form field fills. Most share the field's name; some are derived by sla-fill.js or toDocData.
function tagsFor(k) {
  let m;
  // A switch has no tag of its own (its row is left out when off), so it points at its row's other tags.
  if ((m = k.match(/^sw_on(\d)$/))) return SOFTWARE.find((s) => s.n === +m[1]).fields.map(([f]) => f);
  if ((m = k.match(/^svc_on(\d+)$/))) return ['svcn' + m[1]];
  const out = [k];
  if (k.startsWith('cmain_')) out.push('client_contact_' + k.slice(6));
  return out;
}
const TAG_KEY = {};
Object.keys(F).forEach((k) => tagsFor(k).forEach((t) => { if (!TAG_KEY[t]) TAG_KEY[t] = k; }));

let activeKey = null, tbcCount = 0;
const reduceMotion = window.matchMedia('(prefers-reduced-motion: reduce)');

// Highlights everywhere a field appears in the preview and, if asked, scrolls to its first place in the body.
function showField(k, scroll) {
  const paper = $('#paper');
  paper.querySelectorAll('.sla-f.hit').forEach((e) => e.classList.remove('hit'));
  activeKey = k && F[k] ? k : null;
  const tags = new Set(activeKey ? tagsFor(activeKey) : []);
  const hits = [...paper.querySelectorAll('.sla-f')].filter((e) => tags.has(e.dataset.tag));
  hits.forEach((e) => e.classList.add('hit'));
  if (hits.length) setPaperState(`${F[activeKey].label}: ${hits.length} place${hits.length > 1 ? 's' : ''}`, 'field');
  else setPaperState(tbcCount ? `${tbcCount} still TBC` : 'Nothing left to fill in', tbcCount ? 'todo' : 'done');
  if (scroll && hits.length) {
    const t = hits.find((e) => e.closest('article')) || hits[0];
    const top = paper.scrollTop + t.getBoundingClientRect().top - paper.getBoundingClientRect().top - paper.clientHeight / 3;
    paper.scrollTo({ top: Math.max(0, top), behavior: reduceMotion.matches ? 'auto' : 'smooth' });
  }
}

// Clicking a filled value in the preview opens the field that fills it.
$('#paper').addEventListener('click', (e) => {
  const s = e.target.closest('.sla-f'); if (!s) return;
  if (editing) e.preventDefault();
  const k = TAG_KEY[s.dataset.tag]; if (!k) return;
  if ($('.paper-col').classList.contains('big')) togglePaperSize(false);
  if (F[k].step === 'team') { openTeam(true); const i = $(`#drawer [data-k="${k}"]`); if (i) i.focus(); return; }
  const idx = STEPS.findIndex((st) => st.id === F[k].step); if (idx < 0) return;
  if (['review_date', 'renewal_notice', 'version', 'rev_date', 'rev_author', 'rev_desc'].includes(k)) detailsOpen = true;
  go(idx, k);
  showField(k, true);
});

// ---- edit wording ----------------------------------------------------------------
// Each editable template paragraph gets a \uE003<index>\uE004 marker (prepareDocument, preview only).
// tagParagraphs moves it to p[data-pid] so an edit can be saved against that template paragraph.
function tagParagraphs(root) {
  const walker = document.createTreeWalker(root, NodeFilter.SHOW_TEXT, { acceptNode: (n) => (n.nodeValue.includes('\uE003') ? NodeFilter.FILTER_ACCEPT : NodeFilter.FILTER_REJECT) });
  const nodes = []; while (walker.nextNode()) nodes.push(walker.currentNode);
  nodes.forEach((n) => {
    n.nodeValue = n.nodeValue.replace(/\uE003(\d+)\uE004/g, (m, pid) => {
      const p = n.parentNode && n.parentNode.closest('p');
      if (p && !p.dataset.pid) {
        p.dataset.pid = pid;
        if (D.wording && D.wording[pid] && !wordingStale.includes(pid)) p.classList.add('edited');
      }
      return '';
    });
  });
}

let editing = false;
const isEditingText = () => editing && !!document.activeElement && !!document.activeElement.closest && !!document.activeElement.closest('#paper p[data-pid]');

function applyEditable() {
  const paper = $('#paper');
  paper.classList.toggle('editing', editing);
  paper.querySelectorAll('p[data-pid]').forEach((p) => {
    if (editing) { p.contentEditable = 'true'; p.spellcheck = true; p.title = 'Click to change this text'; }
    else { p.removeAttribute('contenteditable'); p.removeAttribute('title'); }
  });
  // Form values stay linked: they are locked chips inside the editable text.
  paper.querySelectorAll('.sla-f').forEach((f) => { if (editing) f.contentEditable = 'false'; else f.removeAttribute('contenteditable'); });
}
function setEditing(on) {
  editing = on;
  $('#editWording').checked = on;
  applyEditable();
  if (on) { togglePaperSize(true); toast('Click any text in the document to change it. Teal parts come from the form and stay linked.', 6000); }
}
$('#editWording').addEventListener('change', (e) => setEditing(e.target.checked));

// The paragraph's text as the template stores it: typed text, with {{tag}} for each linked form value.
function paraSource(p) {
  let out = '';
  const walk = (node) => node.childNodes.forEach((c) => {
    if (c.nodeType === 3) out += c.nodeValue.replace(/\{\{|\}\}/g, (m) => m[0]);   // typed braces must not form a tag
    else if (c.nodeType === 1 && c.classList.contains('sla-f')) out += '{{' + c.dataset.tag + '}}';
    else if (c.nodeType === 1 && c.tagName === 'BR') out += ' ';
    else if (c.nodeType === 1) walk(c);
  });
  walk(p);
  return out.replace(/[\u00a0\s]+/g, ' ').trim();
}
const norm = (t) => String(t || '').replace(/\s+/g, ' ').trim();
// Template text for people: {{tag}} becomes [Field label].
const readable = (t) => String(t || '').replace(/\{\{([a-z0-9_]+)\}\}/g, (m, tag) => '[' + (TAG_KEY[tag] ? F[TAG_KEY[tag]].label : tag) + ']');

function commitPara(p) {
  if (p.dataset.dirty !== '1') return;          // focus without typing must not create a change
  delete p.dataset.dirty;
  const pid = p.dataset.pid, from = paraFrom[pid];
  if (from === undefined) return;
  const to = paraSource(p);
  const w = Object.assign({}, D.wording);
  if (norm(to) === norm(from)) delete w[pid]; else w[pid] = { from, to };
  D.wording = w;
  save();
  if (STEPS[cur].id === 'review') renderPanel();
  schedulePreview(0);
}
function undoWording(pid) {
  const w = Object.assign({}, D.wording);
  if (pid === undefined) Object.keys(w).forEach((k) => delete w[k]); else delete w[pid];
  D.wording = w; save(); renderAll();
  toast(pid === undefined ? 'All wording is back to the FMS Tech standard.' : 'Change undone.');
}

const paperEl = $('#paper');
paperEl.addEventListener('input', (e) => { const p = e.target.closest && e.target.closest('p[data-pid]'); if (p) p.dataset.dirty = '1'; });
paperEl.addEventListener('focusout', (e) => { if (editing && e.target.matches && e.target.matches('p[data-pid]')) commitPara(e.target); });
paperEl.addEventListener('keydown', (e) => {
  const p = e.target.closest && e.target.closest('p[data-pid]'); if (!p || !editing) return;
  // One template paragraph per edit: Enter saves instead of splitting it.
  if (e.key === 'Enter') { e.preventDefault(); p.blur(); }
  if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); delete p.dataset.dirty; p.blur(); previewKey = null; schedulePreview(0); }
});
paperEl.addEventListener('paste', (e) => {
  if (!editing || !e.target.closest || !e.target.closest('p[data-pid]')) return;
  e.preventDefault();
  document.execCommand('insertText', false, (e.clipboardData.getData('text/plain') || '').replace(/\s+/g, ' '));
});

function showPara(pid) {
  togglePaperSize(true);
  const p = $(`#paper p[data-pid="${pid}"]`); if (!p) return;
  const paper = $('#paper');
  paper.scrollTop += p.getBoundingClientRect().top - paper.getBoundingClientRect().top - paper.clientHeight / 3;
  p.classList.add('flash'); setTimeout(() => p.classList.remove('flash'), 1200);
}

// Larger view only: null = fit to width, otherwise the zoom the user picked (1 = real page size).
let paperZoom = null;
const ZOOM_MIN = 0.3, ZOOM_MAX = 3, ZOOM_STEP = 0.1;

// Scales the A4 pages to the width of the preview column, or to the user's zoom in the larger view.
function fitPaper() {
  const doc = $('#paper .paper-doc'); if (!doc) return;
  const page = doc.querySelector('section.sla-docx'); if (!page) return;
  doc.style.zoom = 1;
  const need = page.offsetWidth + 32;
  const fit = Math.min(1, ($('#paper').clientWidth - 2) / need);
  const big = $('.paper-col').classList.contains('big');
  const z = big && paperZoom !== null ? paperZoom : fit;
  doc.style.zoom = z;
  $('#btnZoomFit').textContent = Math.round(z * 100) + '%';
  $('#btnZoomOut').disabled = z <= ZOOM_MIN + 0.001;
  $('#btnZoomIn').disabled = z >= ZOOM_MAX - 0.001;
}

// Changes the zoom and keeps the same spot of the document in the middle of the view.
function setPaperZoom(dir) {
  const paper = $('#paper'), doc = $('#paper .paper-doc'); if (!doc) return;
  const now = parseFloat(doc.style.zoom) || 1;
  const cx = (paper.scrollLeft + paper.clientWidth / 2) / paper.scrollWidth;
  const cy = (paper.scrollTop + paper.clientHeight / 2) / paper.scrollHeight;
  // Steps land on round tens (87% -> 90% -> 100%), so the label stays readable.
  paperZoom = dir === 0 ? null
    : Math.min(ZOOM_MAX, Math.max(ZOOM_MIN, dir > 0 ? Math.floor(now * 10 + 1.001) / 10 : Math.ceil(now * 10 - 1.001) / 10));
  fitPaper();
  paper.scrollLeft = cx * paper.scrollWidth - paper.clientWidth / 2;
  paper.scrollTop = cy * paper.scrollHeight - paper.clientHeight / 2;
}

// Scrolls the preview to the part of the document the current step fills.
function scrollPaper() {
  const paper = $('#paper');
  const text = STEP_HEADING[STEPS[cur].id];
  if (!text) { paper.scrollTop = 0; return; }
  // Only heading-styled paragraphs: the Contents table repeats the same text in plain paragraphs.
  const hit = [...paper.querySelectorAll('section.sla-docx p[class*="_heading"]')].find((p) => p.textContent.includes(text));
  paper.scrollTop = hit ? paper.scrollTop + hit.getBoundingClientRect().top - paper.getBoundingClientRect().top - 12 : 0;
}

function togglePaperSize(big) {
  const col = $('.paper-col');
  big = big ?? !col.classList.contains('big');
  col.classList.toggle('big', big);
  if (!big) paperZoom = null; // each larger view opens fitted to width
  $('#scrim').classList.toggle('open', big);
  $('#btnPaperSize span').textContent = big ? 'Smaller view' : 'Larger view';
  if (!big && editing) { const a = document.activeElement; if (a && a.closest && a.closest('#paper')) a.blur(); setEditing(false); }
  fitPaper(); scrollPaper();
}
window.addEventListener('resize', fitPaper);

// ---- render --------------------------------------------------------------------
let cur = 0;
function renderSteps() {
  $('#steps').innerHTML = STEPS.map((s, i) => {
    const b = s.id === 'review' ? null : blanks(s.id).length;
    const state = b === null ? '' : b ? 'todo' : 'done';
    const sub = b === null ? 'Check and download' : b ? `${b} blank` : 'Complete';
    return `<li><button type="button" data-step="${i}" class="${state}"${i === cur ? ' aria-current="step"' : ''}><b>${i + 1}. ${s.title}</b><small>${sub}</small></button></li>`;
  }).join('');
}
function renderPanel() {
  const s = STEPS[cur];
  const b = s.id === 'review' ? 0 : blanks(s.id).length;
  $('#panel').innerHTML = s.render() + (s.id === 'review' ? '' : `
    <div class="nav-row">
      ${cur ? '<button class="sbtn" type="button" id="prev">Back</button>' : '<span></span>'}
      <span class="count">${b ? `${b} blank on this step. You can fill ${b > 1 ? 'them' : 'it'} later.` : ''}</span>
      <button class="sbtn primary" type="button" id="next">Next: ${STEPS[cur + 1].title}</button>
    </div>`);
}
function markEmpty() {
  const miss = new Set(['client', 'contacts', 'coverage', 'terms', 'team'].flatMap(blanks));
  app.querySelectorAll('input[data-k]:not([type=checkbox])').forEach((e) => e.classList.toggle('empty', miss.has(e.dataset.k)));
}
function renderAll() { renderSteps(); renderPanel(); markEmpty(); schedulePreview(); }
function go(i, focusKey) {
  cur = i; activeKey = null; renderAll(); scrollPaper(); showField(null);
  const target = focusKey && $(`#panel [data-k="${focusKey}"]`);
  if (target) { target.scrollIntoView({ block: 'center' }); target.focus(); return; }
  const top = $('#steps').getBoundingClientRect().top;
  if (top < 0) $('#steps').scrollIntoView({ block: 'start' });
  const h = $('#panel h2'); h.tabIndex = -1; h.focus({ preventScroll: true });
}
function toast(msg, ms = 3500) { const s = $('#status'); s.textContent = msg; s.style.display = 'block'; clearTimeout(toast.t); toast.t = setTimeout(() => { s.style.display = 'none'; }, ms); }

// ---- editing -------------------------------------------------------------------
// Typing only refreshes the counts and the preview; the step is re-rendered when its shape changes.
const RESHAPE = new Set();
app.addEventListener('input', (e) => {
  const k = e.target.dataset.k;
  if (!k || !(k in F)) return;
  const prevName = D.client_name;
  D[k] = e.target.type === 'checkbox' ? e.target.checked : e.target.value;
  // Short name follows the legal name until the user types their own.
  if (k === 'client_name' && (isBlank('client_short') || D.client_short === firstWord(prevName))) {
    D.client_short = firstWord(D.client_name);
    const s = $('[data-k="client_short"]'); if (s) s.value = D.client_short;
  }
  if (k === 'effective_date' && D.effective_date && reviewAuto) {
    D.review_date = plusYear(D.effective_date);
    const r = $('[data-k="review_date"]'); if (r) r.value = D.review_date;
  }
  if (k === 'review_date') reviewAuto = false;
  if (k.startsWith('sw_on') || k.startsWith('svc_on')) {
    // Each coverage table must keep at least one row: an SLA that covers nothing is not a document.
    const group = k.startsWith('sw_on') ? SOFTWARE.map((s) => 'sw_on' + s.n) : SERVICES.map((_, i) => 'svc_on' + (i + 1));
    if (!e.target.checked && !group.some((g) => D[g])) {
      D[k] = true; e.target.checked = true;
      toast(k.startsWith('sw_on') ? 'Keep at least one software component switched on.' : 'Keep at least one support service switched on.');
      return;
    }
    e.target.closest('.trow').classList.toggle('off', !e.target.checked);
  }
  save();
  if (RESHAPE.has(k)) { renderAll(); return; }
  renderSteps(); markEmpty(); schedulePreview();
  const c = $('#panel .nav-row .count');
  if (c) { const b = blanks(STEPS[cur].id).length; c.textContent = b ? `${b} blank on this step. You can fill ${b > 1 ? 'them' : 'it'} later.` : ''; }
});
app.addEventListener('change', (e) => {
  if (e.target.dataset.pick !== undefined) { pickMember(e.target.dataset.pick, e.target.value); return; }
  if (e.target.id === 'clientPick') { openClient(e.target.value); return; }
  if (!e.target.dataset.mode) return;
  termsMode = e.target.dataset.mode;
  if (termsMode === 'standard') {
    const changed = STD_KEYS.filter((k) => String(D[k] ?? '') !== String(F[k].def));
    changed.forEach((k) => { D[k] = F[k].def; });
    save();
    if (changed.length) toast('Targets and release rules reset to the FMS Tech standard.');
  }
  renderAll();
});
app.addEventListener('focusin', (e) => {
  const k = e.target.dataset && e.target.dataset.k;
  if (k && k in F && k !== activeKey) showField(k, true);
});
app.addEventListener('toggle', (e) => { if (e.target.id === 'docDetails') detailsOpen = e.target.open; }, true);

app.addEventListener('click', (e) => {
  const t = e.target.closest('button'); if (!t) return;
  if (t.dataset.step) go(+t.dataset.step);
  else if (t.dataset.go) go(+t.dataset.go, t.dataset.focus);
  else if (t.hasAttribute('data-team')) openTeam(true);
  else if (t.id === 'next') go(cur + 1);
  else if (t.id === 'prev') go(cur - 1);
  else if (t.id === 'allSvc') { SERVICES.forEach((_, i) => { D['svc_on' + (i + 1)] = true; }); save(); renderAll(); }
  else if (t.id === 'btnGen') generate();
  else if (t.id === 'btnTeam') openTeam(true);
  else if (t.id === 'btnCloseTeam') openTeam(false);
  else if (t.id === 'btnPaperSize') togglePaperSize();
  else if (t.id === 'btnZoomIn') setPaperZoom(1);
  else if (t.id === 'btnZoomOut') setPaperZoom(-1);
  else if (t.id === 'btnZoomFit') setPaperZoom(0);
  else if (t.hasAttribute('data-undo-all')) undoWording();
  else if (t.dataset.undo !== undefined) undoWording(t.dataset.undo);
  else if (t.dataset.showPid !== undefined) showPara(t.dataset.showPid);
  else if (t.hasAttribute('data-edit-wording')) setEditing(true);
  else if (t.dataset.removeMember !== undefined) removeMember(+t.dataset.removeMember);
});

// ---- FMS Tech team drawer --------------------------------------------------------
// Each role has a dropdown of saved FMS Tech people; picking one fills that role's fields.
// Typed details are saved (people and the support desk) when the drawer closes. See persistTeam.
$('#teamBody').insertAdjacentHTML('beforeend', [
  ...ROLES.map((r) => [r.h, r.p === 'fms_contact' ? ['fms_contact_name', 'fms_contact_role', 'fms_contact_email', 'fms_contact_phone'] : [`${r.p}_name`, `${r.p}_email`, `${r.p}_phone`],
    r.p === 'fms_contact' ? ['Name', 'Job title', 'Email', 'Phone'] : null, r.p]),
  ['Support desk', ['support_email', 'support_phone', 'after_hours_phone'], ['Email', 'Phone or hotline', 'After-hours P1 line']],
].map(([h, ks, ls, p]) => `<div class="group"><h3>${h}</h3>${p ? `<div class="pick-row"><select data-pick="${p}" aria-label="${esc(h)}: choose a saved person"></select></div>` : ''}<div class="fields">${ks.map((k, i) =>
  `<label class="f"><span>${(ls || ['Name', 'Email', 'Phone'])[i]}</span><input type="${k.endsWith('email') ? 'email' : 'text'}" data-k="${k}"></label>`).join('')}</div></div>`).join('') +
  '<div class="group"><h3>Saved people <small>offered in the dropdowns above</small></h3><ul class="people-list" id="peopleList"></ul></div>');

function renderPickers() {
  ROLES.forEach(({ p }) => {
    const s = $(`#drawer [data-pick="${p}"]`); if (!s) return;
    const cur = String(D[p + '_name'] || '').trim().toLowerCase();
    s.innerHTML = `<option value="">${MEMBERS.length ? 'Choose a saved person…' : 'No saved people yet: type the details below'}</option>` +
      MEMBERS.map((m) => `<option value="${m.id}"${m.name.toLowerCase() === cur ? ' selected' : ''}>${esc(m.name)}${m.jobTitle ? ' (' + esc(m.jobTitle) + ')' : ''}</option>`).join('');
  });
  $('#peopleList').innerHTML = MEMBERS.length
    ? MEMBERS.map((m) => `<li><span>${esc(m.name)} <small>${esc([m.jobTitle, m.email, m.phone].filter(Boolean).join(' · '))}</small></span>` +
      `<button type="button" class="sbtn link danger" data-remove-member="${m.id}">Remove</button></li>`).join('')
    : '<li><small>Nobody yet. People you enter above are added when you click Done.</small></li>';
}
function pickMember(p, id) {
  const m = MEMBERS.find((x) => String(x.id) === String(id)); if (!m) return;
  const role = ROLES.find((r) => r.p === p);
  D[p + '_name'] = m.name; D[p + '_email'] = m.email || ''; D[p + '_phone'] = m.phone || '';
  if (role.jobTitle && m.jobTitle) D[role.jobTitle] = m.jobTitle;
  $('#drawer').querySelectorAll('[data-k]').forEach((i) => { i.value = D[i.dataset.k] ?? ''; });
  save(); markEmpty(); schedulePreview();
}
async function removeMember(id) {
  const m = MEMBERS.find((x) => x.id === id); if (!m) return;
  if (!confirm(`Remove ${m.name} from the saved people? Clients already saved keep their details.`)) return;
  // lastTeamSent is cleared so that, if the removed person still fills a role, Done saves them again.
  try { MEMBERS = (await api(`${app.dataset.apiDeleteMember}/${id}`, {})).members || []; lastTeamSent = ''; renderPickers(); toast(`${m.name} removed.`); }
  catch (err) { toast('Could not remove: ' + err.message, 8000); }
}

function teamPayload() {
  const team = {}; TEAM_FIELDS.forEach((k) => { team[k] = D[k] ?? ''; });
  const members = ROLES.map((r) => ({ name: D[r.p + '_name'] || '', jobTitle: r.jobTitle ? D[r.jobTitle] || '' : '', email: D[r.p + '_email'] || '', phone: D[r.p + '_phone'] || '' }))
    .filter((m) => String(m.name).trim());
  return { team, members };
}
// Saves the team details for everyone and adds or updates the people named in them.
async function persistTeam() {
  const body = teamPayload(), sig = JSON.stringify(body);
  if (sig === lastTeamSent) return;
  try {
    MEMBERS = (await api(app.dataset.apiSaveTeam, body)).members || [];
    TEAM_DB = body.team; lastTeamSent = sig; renderPickers();
  } catch (err) { toast('FMS Tech team details were not saved: ' + err.message, 8000); }
}

function openTeam(open) {
  if (open) { $('#drawer').querySelectorAll('[data-k]').forEach((i) => { i.value = D[i.dataset.k] ?? ''; }); renderPickers(); }
  $('#drawer').classList.toggle('open', open); $('#scrim').classList.toggle('open', open);
  $('#drawer').setAttribute('aria-hidden', String(!open));
  if (open) { markEmpty(); $('#drawer [data-k]').focus(); } else { renderAll(); $('#btnTeam').focus(); persistTeam(); }
}
// The scrim and Escape close whichever overlay is open: the team drawer or the larger preview.
function closeOverlay() {
  if ($('#drawer').classList.contains('open')) openTeam(false);
  else if ($('.paper-col').classList.contains('big')) togglePaperSize(false);
}
$('#scrim').addEventListener('click', closeOverlay);
document.addEventListener('keydown', (e) => { if (e.key === 'Escape') closeOverlay(); });

// ---- output formatting -----------------------------------------------------------
function toDocData(d) {
  const o = Object.assign({}, d);
  // Service credits are never offered: the template's {{#credits}} section is always left out and later sections renumber.
  o.include_credits = false;
  o.effective_date = longDate(d.effective_date);
  o.review_date = longDate(d.review_date);
  o.rev_date = shortDate(d.rev_date);
  for (let i = 1; i <= 12; i++) o['svc' + i] = d['svc_on' + i] ? 'Yes' : 'No';
  SOFTWARE.forEach((s) => {
    o['sw_cov' + s.n] = d['sw_on' + s.n] ? 'Yes' : 'No';
    // An uncovered component still needs readable text in its row.
    if (!d['sw_on' + s.n]) s.fields.forEach(([k]) => { if (!String(o[k] || '').trim()) o[k] = '—'; });
  });
  if (!o.sw_web_url && o.sw_web_ver) o.sw_web_url = '—';
  return o;
}

// ---- generate --------------------------------------------------------------------
// The Word template is served by SlaGeneratorController.Template under the same permission as this page.
let templateBytes = null;
async function loadTemplate() {
  if (templateBytes) return templateBytes;
  const res = await fetch(app.dataset.templateUrl, { credentials: 'same-origin' });
  if (!res.ok) throw new Error('template download failed (HTTP ' + res.status + ')');
  templateBytes = await res.arrayBuffer();
  return templateBytes;
}
function safe(s) { return String(s || '').replace(/[\\/:*?"<>|]+/g, '-').trim(); }
function fileName() { return `FMS Tech SLA - ${safe(D.client_short || D.client_name || 'Client')}${D.sla_ref ? ' - ' + safe(D.sla_ref) : ''} v${safe(D.version || '1.0')}.docx`; }
function download(blob, name) { const a = document.createElement('a'); a.href = URL.createObjectURL(blob); a.download = name; document.body.appendChild(a); a.click(); setTimeout(() => { URL.revokeObjectURL(a.href); a.remove(); }, 1000); }

// Fills the template with the current answers. Used by both the preview and the download.
// mark (preview only): wraps every {{tag}} in private-use marker characters before filling, so the
// preview can tell which text came from which field. tagFields() strips them before anything is shown.
const M_OPEN = '\uE000', M_MID = '\uE001', M_CLOSE = '\uE002';
async function buildDocx(mark) {
  const zip = await JSZip.loadAsync(await loadTemplate());
  const hasWording = Object.keys(D.wording || {}).length > 0;
  // Without wording changes the download uses the template text untouched.
  if (mark || hasWording) {
    const f = zip.file('word/document.xml');
    zip.file('word/document.xml', prepareDocument(await f.async('string'), D.wording || {}, mark));
  }
  if (mark) {
    for (const path of ['word/document.xml', 'word/header1.xml']) {
      const f = zip.file(path); if (!f) continue;
      zip.file(path, (await f.async('string')).replace(/\{\{([a-z0-9_]+)\}\}/g, (m, k) => M_OPEN + k + M_MID + m + M_CLOSE));
    }
  }
  await SLAFill.fill(zip, toDocData(data()));
  return zip;
}

// ---- wording changes in the template ---------------------------------------------
// Paragraphs are identified by their position among all w:p elements of the TEMPLATE document.xml.
// Each change stores the template text it replaced ("from"); if the template is updated and that
// paragraph no longer has the same text, the change is skipped and listed as not applied.
const W_NS = 'http://schemas.openxmlformats.org/wordprocessingml/2006/main';
let paraFrom = {};       // paragraph index -> template text, from the last build
let wordingStale = [];   // paragraph indexes whose change could not be applied

function xmlText(p) { return [...p.getElementsByTagNameNS(W_NS, 't')].map((t) => t.textContent).join(''); }
// Text boxes, pictures, fields and the service-credits markers stay as they are. Text box paragraphs
// sit inside mc:AlternateContent twice (Word shows one copy), so editing one copy would not show in Word.
function editableXml(p) {
  for (let a = p.parentNode; a && a.nodeType === 1; a = a.parentNode) if (a.localName === 'AlternateContent' || a.localName === 'txbxContent') return false;
  for (const n of ['drawing', 'pict', 'object', 'fldChar', 'fldSimple', 'sdt', 'txbxContent']) if (p.getElementsByTagNameNS(W_NS, n).length) return false;
  if (p.getElementsByTagNameNS('*', 'AlternateContent').length) return false;
  const t = xmlText(p);
  return t.trim() !== '' && !/\{\{[#/]/.test(t);
}
// Replaces the paragraph's runs with one run holding the new text, in the formatting of its longest run.
// Paragraph settings (style, numbering, spacing) and bookmarks are kept.
function rewriteParagraph(xd, p, text) {
  let best = null, bestLen = -1;
  for (const r of p.getElementsByTagNameNS(W_NS, 'r')) {
    const len = [...r.getElementsByTagNameNS(W_NS, 't')].reduce((n, t) => n + t.textContent.length, 0);
    if (len > bestLen) { best = r; bestLen = len; }
  }
  const rPr = best && [...best.childNodes].find((c) => c.localName === 'rPr');
  [...p.childNodes].forEach((c) => { if (['r', 'hyperlink', 'smartTag', 'ins', 'del', 'proofErr'].includes(c.localName)) p.removeChild(c); });
  const r = xd.createElementNS(W_NS, 'w:r');
  if (rPr) r.appendChild(rPr.cloneNode(true));
  const t = xd.createElementNS(W_NS, 'w:t');
  t.setAttributeNS('http://www.w3.org/XML/1998/namespace', 'xml:space', 'preserve');
  t.textContent = SLAFill.clean(text);
  r.appendChild(t);
  p.appendChild(r);
}
function prepareDocument(xml, wording, mark) {
  const xd = new DOMParser().parseFromString(xml, 'application/xml');
  if (xd.getElementsByTagName('parsererror').length) throw new Error('the Word template could not be read');
  const ps = [...xd.getElementsByTagNameNS(W_NS, 'p')];
  const from = {};
  ps.forEach((p, i) => { if (editableXml(p)) from[i] = xmlText(p); });
  const stale = [];
  Object.entries(wording).forEach(([pid, w]) => {
    if (!w || from[pid] === undefined || norm(from[pid]) !== norm(w.from)) { stale.push(pid); return; }
    rewriteParagraph(xd, ps[pid], String(w.to ?? ''));
  });
  if (mark) {
    Object.keys(from).forEach((i) => {
      let t = ps[i].getElementsByTagNameNS(W_NS, 't')[0];
      if (!t) return;
      t.textContent = '\uE003' + i + '\uE004' + t.textContent;
    });
  }
  paraFrom = from; wordingStale = stale;
  return new XMLSerializer().serializeToString(xd);
}

async function generate() {
  const btn = $('#btnGen'); if (btn) { btn.disabled = true; btn.textContent = 'Creating document…'; }
  try {
    const zip = await buildDocx();
    const blob = await zip.generateAsync({ type: 'blob', mimeType: 'application/vnd.openxmlformats-officedocument.wordprocessingml.document', compression: 'DEFLATE' });
    const name = fileName();
    download(blob, name);
    toast('Downloaded ' + name);
  } catch (err) {
    console.error(err); toast('Could not create the document: ' + err.message + '. Reload the page and try again.', 8000);
  } finally {
    if (btn) { btn.disabled = false; btn.textContent = 'Download Word document'; }
  }
}

// ---- stored data API ---------------------------------------------------------------
// GET when body is undefined, otherwise POST JSON with the antiforgery token (validated globally).
async function api(url, body) {
  const headers = { Accept: 'application/json' };
  const opt = { credentials: 'same-origin', headers };
  if (body !== undefined) {
    opt.method = 'POST'; headers['Content-Type'] = 'application/json';
    headers.RequestVerificationToken = ($('input[name="__RequestVerificationToken"]', app) || {}).value || '';
    opt.body = JSON.stringify(body);
  }
  const res = await fetch(url, opt);
  const json = (res.headers.get('content-type') || '').includes('json');
  // An ended session redirects to the sign-in page, which arrives as HTML with status 200.
  if (res.ok && !json) throw new Error('your session has ended. Reload the page and sign in again');
  const out = json ? await res.json() : null;
  if (!res.ok) throw new Error((out && out.error) || 'the server answered HTTP ' + res.status);
  return out;
}
async function refreshData(initial) {
  try {
    const r = await api(app.dataset.apiData);
    MEMBERS = r.members || []; CLIENTS = r.clients || [];
    TEAM_DB = r.team && typeof r.team === 'object' && !Array.isArray(r.team) ? r.team : null;
    if (initial) applySharedTeam();
    renderPickers(); renderClientPick();
  } catch (err) {
    renderClientPick('Saved clients could not load');
    toast('Could not load saved clients and FMS Tech people: ' + err.message, 8000);
  }
}
// On open, the shared team details win for a new client; an open client keeps its own, with gaps filled.
// Nobody saved team details yet: this browser's details become the shared ones.
function applySharedTeam() {
  if (!TEAM_DB) {
    if (TEAM_FIELDS.some((k) => !isBlank(k))) persistTeam();
    return;
  }
  const fresh = isBlank('client_name');
  TEAM_FIELDS.forEach((k) => { if (k in TEAM_DB && (fresh || isBlank(k))) D[k] = String(TEAM_DB[k] ?? ''); });
  if (fresh) lastTeamSent = JSON.stringify(teamPayload());
  save(); dirty = false; renderAll();
}

// ---- saved clients ---------------------------------------------------------------
const fmtDay = (s) => { const d = new Date(s); return isNaN(d) ? '' : d.toLocaleDateString(undefined, { day: 'numeric', month: 'short', year: 'numeric' }); };
const sameName = (a, b) => String(a || '').trim().toLowerCase() === String(b || '').trim().toLowerCase();
function renderClientPick(msg) {
  const s = $('#clientPick');
  if (currentClientId && !CLIENTS.some((c) => c.id === currentClientId)) currentClientId = null;
  if (!currentClientId && !isBlank('client_name')) { const m = CLIENTS.find((c) => sameName(c.clientName, D.client_name)); if (m) currentClientId = m.id; }
  s.innerHTML = `<option value="">${esc(msg || (CLIENTS.length ? (currentClientId ? 'Open another client…' : 'Open a saved client…') : 'No saved clients yet'))}</option>` +
    CLIENTS.map((c) => `<option value="${c.id}"${c.id === currentClientId ? ' selected' : ''} title="${esc(`Saved ${fmtDay(c.updatedDate)}${c.updatedBy ? ' by ' + c.updatedBy : ''}`)}">${esc(c.clientName)}</option>`).join('');
  $('#btnDeleteClient').hidden = !currentClientId;
}
async function openClient(id) {
  if (!id) { renderClientPick(); return; }
  const c = CLIENTS.find((x) => String(x.id) === String(id)); if (!c) return;
  if (dirty && !isBlank('client_name') && !confirm(`Open ${c.clientName}? Changes to the current form that are not saved will be lost.`)) { renderClientPick(); return; }
  try {
    const parsed = await api(`${app.dataset.apiClient}/${c.id}`);
    if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) throw new Error('the saved data is not readable');
    setData(Object.assign(defaults(), parsed)); currentClientId = c.id;
    save(); dirty = false; go(0); renderClientPick(); toast('Opened ' + c.clientName);
  } catch (err) { renderClientPick(); toast('Could not open the client: ' + err.message, 8000); }
}
$('#btnSave').addEventListener('click', async () => {
  if (isBlank('client_name')) { go(0, 'client_name'); toast('Enter the client legal name before saving.'); return; }
  const other = CLIENTS.find((c) => sameName(c.clientName, D.client_name) && c.id !== currentClientId);
  if (other && !confirm(`A client named ${other.clientName} is already saved. Replace it with this form?`)) return;
  const btn = $('#btnSave'); btn.disabled = true;
  try {
    await persistTeam();
    const r = await api(app.dataset.apiSaveClient, data());
    CLIENTS = r.clients || []; currentClientId = r.id; dirty = false;
    renderClientPick(); toast(`Saved ${D.client_name}. Everyone with SLA access can open it.`);
  } catch (err) { toast('Could not save the client: ' + err.message, 8000); }
  finally { btn.disabled = false; }
});
$('#btnDeleteClient').addEventListener('click', async () => {
  const c = CLIENTS.find((x) => x.id === currentClientId); if (!c) return;
  if (!confirm(`Delete the saved client ${c.clientName} for everyone? The form stays filled in until you clear it.`)) return;
  try { CLIENTS = (await api(`${app.dataset.apiDeleteClient}/${c.id}`, {})).clients || []; currentClientId = null; dirty = true; renderClientPick(); toast(c.clientName + ' deleted.'); }
  catch (err) { toast('Could not delete: ' + err.message, 8000); }
});
$('#btnExport').addEventListener('click', () => {
  download(new Blob([JSON.stringify(data(), null, 2)], { type: 'application/json' }), `SLA profile - ${safe(D.client_short || D.client_name || 'client')}.json`);
});
$('#btnLoad').addEventListener('click', () => $('#fileIn').click());
$('#fileIn').addEventListener('change', async (e) => {
  const f = e.target.files[0]; if (!f) return;
  try {
    const parsed = JSON.parse(await f.text());
    if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) throw new Error('not an object');
    setData(Object.assign(defaults(), parsed)); currentClientId = null; save(); go(0); renderClientPick();
    toast('Opened ' + f.name + '. Click Save client to store it for everyone.');
  } catch (err) { toast('That file is not a saved SLA client. Choose a .json file made with "Download .json".'); }
  e.target.value = '';
});
// The new client starts with the shared team details (or this form's, if none are saved yet).
$('#btnNew').addEventListener('click', () => {
  if (dirty && !isBlank('client_name') && !confirm('Start a new client? Changes to the current form that are not saved will be lost.')) return;
  const d = defaults();
  Object.values(F).filter((f) => f.team).forEach((f) => { d[f.k] = TEAM_DB && f.k in TEAM_DB ? String(TEAM_DB[f.k] ?? '') : D[f.k]; });
  setData(d); currentClientId = null; save(); dirty = false; go(0); renderClientPick();
  toast('Client fields cleared. FMS Tech team details kept.');
});

load();
renderAll();
refreshData(true);
})();
