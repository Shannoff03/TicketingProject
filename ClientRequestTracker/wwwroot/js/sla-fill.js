/* SLA fill engine. Works in the browser (window.SLAFill) and in Node (module.exports).
 * Input: a JSZip instance holding the tagged template, and the form data object.
 * Output: the same zip with document.xml and header1.xml filled in. */
(function (root) {
  const TOC_RIGHT = ['Defect Fixes and Releases', 'Change Requests and Enhancements',
    'Client Responsibilities', 'Exclusions', 'Reporting and Service Reviews',
    'Service Credits', 'Key Contacts', 'Confidentiality and Data Protection',
    'Review and Amendments', 'Approval and Signatures'];
  // The {{#credits}} / {{/credits}} marker paragraph as [start, end], whatever its paragraph or run formatting.
  // (An exact-string match broke once a formatting pass added <w:pPr> to the markers.)
  function markPara(xml, s) {
    const i = xml.indexOf('{{' + s + 'credits}}');
    if (i < 0) return null;
    const a = Math.max(xml.lastIndexOf('<w:p>', i), xml.lastIndexOf('<w:p ', i));
    const b = xml.indexOf('</w:p>', i) + '</w:p>'.length;
    return a < 0 ? null : [a, b];
  }

  // Word refuses a file that holds control characters or half a surrogate pair, for example from pasted text.
  // U+E000 to U+E004 are the preview's own markers (see buildDocx in sla-generator.js).
  const clean = (s) => String(s).replace(/[\u0000-\u0008\u000B\u000C\u000E-\u001F\uE000-\uE004\uFFFE\uFFFF]/g, '')
    .replace(/[\uD800-\uDBFF](?![\uDC00-\uDFFF])|(?<![\uD800-\uDBFF])[\uDC00-\uDFFF]/g, '');
  const esc = (s) => clean(s).replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;');

  // P2 targets run in business hours, so "8 hours" reads "8 business hours" in the escalation matrix.
  const biz = (v) => (/business/i.test(v) ? v : v.replace(/\b(hours?)\s*$/i, 'business $1'));

  function removeRow(xml, token) {
    const i = xml.indexOf(token);
    if (i < 0) return xml;
    const s = Math.max(xml.lastIndexOf('<w:tr>', i), xml.lastIndexOf('<w:tr ', i));
    const e = xml.indexOf('</w:tr>', i) + '</w:tr>'.length;
    return xml.slice(0, s) + xml.slice(e);
  }

  // The <w:tbl> element that contains `token`, as [start, end]. The coverage tables hold no nested tables.
  function tableAround(xml, token) {
    const i = xml.indexOf(token);
    if (i < 0) return null;
    const s = xml.lastIndexOf('<w:tbl>', i);
    const e = xml.indexOf('</w:tbl>', i) + '</w:tbl>'.length;
    return s < 0 ? null : [s, e];
  }

  // Removes grid column `col` from a table and gives its width to column `to`, in the grid and in every row.
  // The table stays the same total width. Assumes no merged cells (gridSpan/vMerge), as in the coverage tables.
  function dropColumn(tbl, col, to) {
    const widths = [...tbl.matchAll(/<w:gridCol w:w="(\d+)"\/>/g)].map((m) => +m[1]);
    if (col >= widths.length || to >= widths.length) return tbl;
    const add = widths[col];
    let n = 0;
    tbl = tbl.replace(/<w:gridCol w:w="(\d+)"\/>/g, (m, w) => {
      const i = n++;
      return i === col ? '' : i === to ? `<w:gridCol w:w="${+w + add}"/>` : m;
    });
    return tbl.replace(/<w:tr[ >][\s\S]*?<\/w:tr>/g, (row) => {
      const cells = [...row.matchAll(/<w:tc>[\s\S]*?<\/w:tc>/g)];
      if (cells.length !== widths.length) return row;
      let out = row;
      // Right to left, so earlier match positions stay valid.
      for (let i = cells.length - 1; i >= 0; i--) {
        const c = cells[i];
        let rep = c[0];
        if (i === col) rep = '';
        else if (i === to) rep = rep.replace(/<w:tcW w:w="(\d+)"/, (m, w) => `<w:tcW w:w="${+w + add}"`);
        out = out.slice(0, c.index) + rep + out.slice(c.index + c[0].length);
      }
      return out;
    });
  }

  // Coverage tables list only what is switched on: switched-off rows go, and the Yes/No column goes with them.
  // `token` finds the table, `prefix` + i is each row's Yes/No tag.
  function coverageTable(xml, v, token, prefix, count, col, to) {
    const span = tableAround(xml, token);
    if (!span) return xml;
    let tbl = xml.slice(span[0], span[1]);
    for (let i = 1; i <= count; i++) if (v[prefix + i] === 'No') tbl = removeRow(tbl, '{{' + prefix + i + '}}');
    tbl = dropColumn(tbl, col, to);
    return xml.slice(0, span[0]) + tbl + xml.slice(span[1]);
  }

  function derive(d) {
    const v = Object.assign({}, d);
    const credits = !!d.include_credits;
    // Sections 18-21 move up one place when Service Credits (17) is left out.
    [18, 19, 20, 21].forEach((n) => { v['s' + n] = String(credits ? n : n - 1); });
    const right = [];
    let n = 12;
    TOC_RIGHT.forEach((t) => {
      if (t === 'Service Credits' && !credits) return;
      right.push(n++ + '. ' + t);
    });
    right.push('Appendix A – Issue Reporting Checklist');
    while (right.length < 11) right.push('');
    right.forEach((t, i) => { v['toc_r' + (i + 1)] = t; });

    v.esc_p1_resp = 'No response within ' + d.t_p1_resp;
    v.esc_p2_resp = 'No response within ' + biz(d.t_p2_resp);
    v.esc_p1_rest = 'Not restored within ' + d.t_p1_rest;
    v.esc_p2_rest = 'Not restored within ' + d.t_p2_rest;
    v.esc_p1_res = 'Not resolved within ' + d.t_p1_res + ', or repeated P1s';
    v.esc_p2_res = 'Not resolved within ' + d.t_p2_res;

    // The client's main contact is also the client entry in Parties and Distribution.
    v.client_contact_name = d.cmain_name; v.client_contact_role = d.cmain_role;
    v.client_contact_email = d.cmain_email; v.client_contact_phone = d.cmain_phone;
    return v;
  }

  function fillXml(xml, v, opts) {
    // Section 4 (services): drop "Included" (col 3), widen Description (col 2).
    // Section 2.2 (software): drop "Covered" (col 2), widen Details / Version (col 1).
    xml = coverageTable(xml, v, '{{svc1}}', 'svc', 12, 3, 2);
    xml = coverageTable(xml, v, '{{sw_cov1}}', 'sw_cov', 5, 2, 1);
    // The table no longer has a Yes/No column, so this instruction no longer fits.
    xml = xml.replace('. Mark each line as included or not included for this client.', '.');
    // The list names people from both sides (client and FMS Tech) who receive this document; say so.
    // The preview puts a paragraph marker (U+E003 index U+E004) in front of the text, so allow one.
    xml = xml.replace(/(<w:t(?: [^>]*)?>(?:\uE003\d+\uE004)?)Distribution List(<\/w:t>)/, '$1Distribution List – Client and FMS Tech$2');
    // Number the remaining service rows 1..n.
    let k = 0;
    for (let i = 1; i <= 12; i++) if (xml.includes('{{svcn' + i + '}}')) v['svcn' + i] = String(++k);

    const open = markPara(xml, '#'), close = markPara(xml, '/');
    if (open && close && close[0] > open[1]) {
      xml = opts.credits
        ? xml.slice(0, open[0]) + xml.slice(open[1], close[0]) + xml.slice(close[1]) // keep the section, drop the markers
        : xml.slice(0, open[0]) + xml.slice(close[1]);                                // drop the whole section
    }
    const missing = new Set();
    xml = xml.replace(/\{\{([a-z0-9_]+)\}\}/g, (m, key) => {
      const val = v[key];
      // The last Contents cell is legitimately blank when Section 17 is left out.
      if (key.startsWith('toc_r') && val === '') return '';
      if (val === undefined || val === null || String(val).trim() === '') {
        missing.add(key);
        return 'TBC';
      }
      return esc(String(val).trim());
    });
    return { xml, missing };
  }

  async function fill(zip, data) {
    const v = derive(data);
    const opts = { credits: !!data.include_credits };
    const missing = new Set();
    for (const path of ['word/document.xml', 'word/header1.xml']) {
      const f = zip.file(path);
      if (!f) continue;
      const r = fillXml(await f.async('string'), v, opts);
      r.missing.forEach((m) => missing.add(m));
      zip.file(path, r.xml);
    }
    return { zip, missing: [...missing] };
  }

  const api = { fill, derive, clean };
  if (typeof module !== 'undefined' && module.exports) module.exports = api;
  else root.SLAFill = api;
})(typeof window !== 'undefined' ? window : globalThis);
