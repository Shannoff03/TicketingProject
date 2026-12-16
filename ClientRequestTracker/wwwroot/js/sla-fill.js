/* SLA fill engine. Works in the browser (window.SLAFill) and in Node (module.exports).
 * Input: a JSZip instance holding the tagged template, and the form data object.
 * Output: the same zip with document.xml and header1.xml filled in. */
(function (root) {
  const TOC_RIGHT = ['Defect Fixes and Releases', 'Change Requests and Enhancements',
    'Client Responsibilities', 'Exclusions', 'Reporting and Service Reviews',
    'Service Credits', 'Key Contacts', 'Confidentiality and Data Protection',
    'Review and Amendments', 'Approval and Signatures'];
  const MARK = (s) => '<w:p><w:r><w:t>{{' + s + 'credits}}</w:t></w:r></w:p>';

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
    if (opts.removeRows) {
      for (let i = 1; i <= 12; i++) if (v['svc' + i] === 'No') xml = removeRow(xml, '{{svc' + i + '}}');
      for (let i = 1; i <= 5; i++) if (v['sw_cov' + i] === 'No') xml = removeRow(xml, '{{sw_cov' + i + '}}');
    }
    // Number the remaining service rows 1..n.
    let k = 0;
    for (let i = 1; i <= 12; i++) if (xml.includes('{{svcn' + i + '}}')) v['svcn' + i] = String(++k);

    if (opts.credits) {
      xml = xml.split(MARK('#')).join('').split(MARK('/')).join('');
    } else {
      const a = xml.indexOf(MARK('#'));
      const b = xml.indexOf(MARK('/'));
      if (a >= 0 && b > a) xml = xml.slice(0, a) + xml.slice(b + MARK('/').length);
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
    const opts = { credits: !!data.include_credits, removeRows: !!data.remove_unused_rows };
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
