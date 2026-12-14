'use strict';

const byId = id => document.getElementById(id);
const bridge = window.chrome?.webview;
const send = command => bridge?.postMessage(command === 'ready' ? command : version + ':' + command);
const rangeText = record => record.range || '未提供參考範圍';
const statusText = record => record.status || '待確認';
const numberText = new Intl.NumberFormat('zh-TW', { maximumSignificantDigits: 5 });
let records = [];
let version = 0;

function element(tag, className, text) {
  const node = document.createElement(tag);
  if (className) node.className = className;
  if (text != null) node.textContent = text;
  return node;
}

function statusTone(record) {
  const status = statusText(record).trim();
  if (/^(正常|參考範圍內|stable|normal)$/i.test(status)) return 'normal';
  if (/^(異常|偏高|偏低|超出範圍|abnormal|high|low)$/i.test(status)) return 'abnormal';
  if (/^(追蹤|需追蹤|需要追蹤|臨界|接近邊界)$/i.test(status)) return 'follow';
  return 'unknown';
}

function attentionPriority(record) {
  return statusTone(record) === 'abnormal' ? 0 : 1;
}

function recordButton(record) {
  const button = element('button', 'tide-report-link', record.item);
  button.type = 'button';
  button.addEventListener('click', () => send('record:' + record.index));
  return button;
}

function renderRows(id, rows, columns, cells, emptyText) {
  const body = byId(id);
  body.replaceChildren();
  if (!rows.length) {
    const cell = body.insertRow().insertCell();
    cell.colSpan = columns;
    cell.textContent = emptyText;
    return;
  }
  const fragment = document.createDocumentFragment();
  for (const record of rows) {
    const row = element('tr');
    for (const value of cells(record)) {
      const cell = row.insertCell();
      if (value instanceof Node) cell.append(value);
      else cell.textContent = value;
    }
    fragment.append(row);
  }
  body.append(fragment);
}

const badge = record => element('span', 'archive-status ' + statusTone(record), statusText(record));
const formatResult = record => [record.result, record.unit].filter(Boolean).join(' ');
function compactCells(record) {
  const status = badge(record);
  if (!record.canReviewStatus) return [record.date, recordButton(record), formatResult(record), status];
  const review = element('button', 'archive-status unknown ai-status', '待確認 · AI 判讀');
  review.type = 'button';
  review.setAttribute('aria-label', record.date + ' ' + record.item + '，待確認，使用 AI 判讀');
  review.addEventListener('click', () => send('ai-status:' + record.index));
  return [record.date, recordButton(record), formatResult(record), review];
}

function renderArchive() {
  const category = byId('category').value;
  renderRows('archiveRows', records.filter(record => !category || record.category === category), 7, record => [
    record.date, element('span', 'archive-category ' + (record.category === '血液檢查' ? 'blood' : 'exam'), record.category),
    recordButton(record), record.result, record.unit || '—', rangeText(record), badge(record)
  ], '這個類別沒有紀錄');
}

function referenceBounds(text) {
  const range = String(text || '').trim();
  const between = range.match(/^([+-]?\d+(?:\.\d+)?)\s*(?:-|–|—|~|～|至)\s*([+-]?\d+(?:\.\d+)?)$/);
  if (between && +between[1] <= +between[2]) return { min: +between[1], max: +between[2] };
  const limit = range.match(/^(<=|>=|<|>|≤|≥)\s*([+-]?\d+(?:\.\d+)?)$/);
  if (!limit) return null;
  const inclusive = limit[1].length === 2 || /[≤≥]/.test(limit[1]);
  return /[<≤]/.test(limit[1]) ? { max: +limit[2], inclusive } : { min: +limit[2], inclusive };
}

function chartTone(record, bounds) {
  if (!bounds) return 'unknown';
  const low = bounds.min != null && (record.value < bounds.min || (record.value === bounds.min && bounds.inclusive === false));
  const high = bounds.max != null && (record.value > bounds.max || (record.value === bounds.max && bounds.inclusive === false));
  return low || high ? 'out' : 'in';
}

function renderChart(host, group, interactive, measurement = false) {
  const measured = group.records.map(record => ({
    record, time: Date.parse(record.date + 'T00:00:00Z'), bounds: referenceBounds(record.range)
  }));
  const width = interactive ? 650 : 420;
  const height = interactive ? 290 : 176;
  const left = 64, right = width - 52, top = 25, bottom = height - 44;
  const start = measured[0].time, end = measured.at(-1).time;
  const scale = measured.flatMap(({ record, bounds }) => [record.value, bounds?.min, bounds?.max].filter(Number.isFinite));
  const min = scale.reduce((a, b) => Math.min(a, b), Infinity);
  const max = scale.reduce((a, b) => Math.max(a, b), -Infinity);
  const pad = (max - min || Math.abs(max) || 1) * .12;
  const low = min - pad, high = max + pad;
  const x = time => start === end ? (left + right) / 2 : left + (time - start) / (end - start) * (right - left);
  const y = value => bottom - (value - low) / (high - low) * (bottom - top);
  const svg = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
  svg.setAttribute('viewBox', '0 0 ' + width + ' ' + height);
  svg.setAttribute('role', interactive ? 'group' : 'img');
  svg.setAttribute('aria-label', group.name + '，歷次數值');
  function mark(tag, attrs, text) {
    const node = document.createElementNS(svg.namespaceURI, tag);
    for (const [name, value] of Object.entries(attrs)) node.setAttribute(name, value);
    if (text != null) node.textContent = text;
    svg.append(node);
    return node;
  }

  const boundsKey = bounds => JSON.stringify(bounds);
  const shared = measured[0].bounds && measured.every(point => boundsKey(point.bounds) === boundsKey(measured[0].bounds));
  const drawRange = (bounds, x1, x2) => {
    if (!bounds) return;
    const upper = bounds.max == null ? top : y(bounds.max);
    const lower = bounds.min == null ? bottom : y(bounds.min);
    mark('rect', { class: 'dash-range', x: x1, y: upper, width: x2 - x1, height: Math.max(0, lower - upper) });
    for (const value of [bounds.min, bounds.max].filter(Number.isFinite))
      mark('line', { class: 'dash-range-line', x1, x2, y1: y(value), y2: y(value) });
  };
  if (shared) drawRange(measured[0].bounds, left, right);
  else {
    const dates = new Map();
    for (const point of measured) {
      if (!dates.has(point.time)) dates.set(point.time, point.bounds);
      else if (boundsKey(dates.get(point.time)) !== boundsKey(point.bounds)) dates.set(point.time, null);
    }
    const times = [...dates.keys()];
    times.forEach((time, index) => {
      const x1 = index === 0 ? left : (x(time) + x(times[index - 1])) / 2;
      const x2 = index === times.length - 1 ? right : (x(time) + x(times[index + 1])) / 2;
      drawRange(dates.get(time), x1, x2);
    });
  }
  for (let tick = 0; tick <= 4; tick++) {
    const value = low + (high - low) * tick / 4, yy = y(value);
    mark('line', { class: 'dash-grid', x1: left, x2: right, y1: yy, y2: yy });
    mark('text', { class: 'dash-axis', x: left - 7, y: yy + 4, 'text-anchor': 'end' }, numberText.format(value));
  }
  mark('text', { class: 'dash-axis', x: left - 7, y: 14, 'text-anchor': 'end' }, group.unit || '無單位');
  const datesByTime = [...new Map(measured.map(point => [point.time, point.record.date]))];
  let lastLabel = -Infinity;
  datesByTime.forEach(([time, date], index) => {
    const xx = x(time), final = index === datesByTime.length - 1;
    if (final || (xx - lastLabel >= 78 && x(end) - xx >= 78)) {
      mark('text', { class: 'dash-axis', x: xx, y: bottom + 19, 'text-anchor': 'middle' }, date);
      lastLabel = xx;
    }
  });
  mark('text', { class: 'dash-axis', x: (left + right) / 2, y: height - 5, 'text-anchor': 'middle' }, measurement ? '量測日期' : '檢查日期');
  if (measured.length > 1) mark('polyline', {
    class: 'dash-line', points: measured.map(point => x(point.time) + ',' + y(point.record.value)).join(' ')
  });
  const tooltip = interactive ? element('p', 'chart-tip') : null;
  if (tooltip) tooltip.hidden = true;
  for (const { record, time, bounds } of measured) {
    const label = (measurement
      ? [record.date, group.name + ' ' + formatResult(record)]
      : [record.date, '數值 ' + formatResult(record), '參考範圍 ' + rangeText(record), '狀態 ' + statusText(record)]).join('\n');
    const dot = mark('circle', {
      class: 'dash-point dash-' + chartTone(record, bounds), cx: x(time), cy: y(record.value), r: interactive ? 6 : 4
    });
    const title = document.createElementNS(svg.namespaceURI, 'title');
    title.textContent = label;
    dot.append(title);
    if (tooltip) {
      dot.setAttribute('tabindex', '0');
      dot.setAttribute('aria-label', label);
      const show = () => { tooltip.textContent = label; tooltip.hidden = false; };
      const hide = () => { tooltip.hidden = true; };
      dot.addEventListener('pointerenter', show);
      dot.addEventListener('pointerleave', hide);
      dot.addEventListener('focus', show);
      dot.addEventListener('blur', hide);
    }
  }
  host.replaceChildren(svg);
  if (tooltip) host.append(tooltip);
}

function showTrend(group) {
  byId('metricTitle').textContent = group.name;
  renderChart(byId('metricChart'), group, true);
  renderRows('metricRows', [...group.records].reverse(), 4, record => [
    record.date, formatResult(record), rangeText(record), badge(record)
  ], '尚無數值紀錄');
  byId('metricDialog').showModal();
}

function renderTrends() {
  const grouped = new Map();
  for (const record of [...records].reverse()) {
    if (!Number.isFinite(record.value) || !Number.isFinite(Date.parse(record.date))) continue;
    const key = JSON.stringify([record.item.trim().toLowerCase(), (record.unit || '').trim()]);
    if (!grouped.has(key)) grouped.set(key, { name: record.item, unit: record.unit, records: [] });
    grouped.get(key).records.push(record);
  }
  const groups = [...grouped.values()].sort((a, b) => a.name.localeCompare(b.name, 'zh-Hant'));
  byId('core').replaceChildren();
  byId('charts').replaceChildren();
  if (!groups.length) {
    byId('core').append(element('p', '', '尚無數值紀錄'));
    byId('charts').append(element('p', 'blank', '尚無數值紀錄'));
  }
  groups.slice(0, 4).forEach(group => {
    const button = element('button', 'tide-wallet');
    button.append(element('span', 'tide-wallet-icon', '↗'), element('b', '', group.name), element('strong', '', formatResult(group.records.at(-1))));
    button.addEventListener('click', () => showTrend(group));
    byId('core').append(button);
  });
  for (const group of groups) {
    const button = element('button', 'dashboard-metric');
    const chart = element('span');
    const title = element('span', 'dashboard-metric-head');
    title.append(element('strong', '', group.name));
    button.append(title, chart);
    renderChart(chart, group, false);
    button.addEventListener('click', () => showTrend(group));
    byId('charts').append(button);
  }
}

function renderActivity() {
  const counts = new Map();
  for (const record of [...records].reverse()) {
    const month = record.date.slice(0, 7);
    counts.set(month, (counts.get(month) || 0) + 1);
  }
  const highest = [...counts.values()].reduce((a, b) => Math.max(a, b), 0);
  const step = Math.max(1, Math.ceil(highest / 4));
  const max = Math.max(3, step * Math.ceil(highest / step));
  const axis = element('div', 'tide-count-axis');
  for (let value = max; value > 0; value -= step) axis.append(element('span', '', value));
  axis.append(element('span', '', 0));
  const bars = element('div', 'tide-bars');
  bars.style.setProperty('--bar-count', counts.size);
  bars.style.setProperty('--grid-step', (100 * step / max) + '%');
  bars.style.minWidth = counts.size * 43 + 'px';
  for (const [month, count] of counts) {
    const slot = element('div', 'tide-bar-slot');
    const bar = element('button', 'tide-bar');
    bar.title = month + ' · ' + count + ' 筆';
    bar.setAttribute('aria-label', bar.title);
    bar.style.setProperty('--fill', (100 * count / max) + '%');
    slot.append(bar, element('span', 'tide-bar-label', month.slice(2).replace('-', '.')));
    bars.append(slot);
  }
  bars.lastElementChild?.firstElementChild.classList.add('latest');
  const plot = element('div', 'activity-plot');
  plot.append(bars);
  byId('activityChart').replaceChildren(axis, plot);
}

function renderTimeline() {
  const list = byId('timeline');
  const scroll = list.scrollTop;
  const fragment = document.createDocumentFragment();
  for (const record of records) {
    const row = element('article', 'event');
    const date = element('time', 'event-date', record.date);
    date.dateTime = record.date;
    const card = element('div', 'event-card');
    card.append(recordButton(record), element('div', 'event-note', formatResult(record)));
    const dot = element('span', 'dot' + (statusTone(record) === 'normal' ? '' : ' amber'));
    dot.setAttribute('aria-hidden', 'true');
    row.append(date, dot, card);
    fragment.append(row);
  }
  list.replaceChildren(fragment);
  list.scrollTop = scroll;
}

const familyContent = ['personalFields', 'weightCharts', 'weightRows', 'currentMedicationRows', 'allMedicationRows'];

function familyEdit(kind, index, label) {
  const button = element('button', 'tide-report-link', '編輯');
  button.type = 'button';
  button.setAttribute('aria-label', label);
  button.dataset.command = kind + ':' + index;
  return button;
}

function renderPersonal(snapshot) {
  const data = snapshot.personal;
  const fields = byId('personalFields');
  const privacy = byId('privacyButton');
  privacy.textContent = snapshot.masked ? '顯示個人資料' : '屏蔽個人資料';
  privacy.setAttribute('aria-pressed', String(snapshot.masked));
  for (const button of document.querySelectorAll('[data-command="details"],[data-command="weight"],[data-command="medication"]'))
    button.hidden = snapshot.demo || snapshot.masked;
  for (const section of ['familyWeight', 'familyMedications']) byId(section).hidden = !data;
  for (const field of familyContent) byId(field).replaceChildren();
  byId('bmiBasis').textContent = '';
  if (!data) {
    byId('medicationHistory').open = false;
    fields.textContent = '個人資料已屏蔽';
    return;
  }

  const values = [...data.fields];
  if (data.summary) values.push({ label: '健康摘要', value: data.summary });
  const dl = element('dl', 'personal-fields');
  for (const { label, value } of values) {
    const field = element('div');
    field.append(element('dt', '', label), element('dd', '', value));
    dl.append(field);
  }
  fields.append(values.length ? dl : element('p', '', '尚未填寫基本資料'));

  const hasBmi = data.height != null;
  byId('bmiHeading').hidden = !hasBmi;
  byId('weightTrends').hidden = !data.weights.length;
  byId('bmiBasis').hidden = !hasBmi;
  if (hasBmi) byId('bmiBasis').textContent = 'BMI 依目前身高 ' + data.height + ' cm 計算。';
  const metrics = [{ name: '體重', unit: 'kg', key: 'kg' }];
  if (hasBmi) metrics.push({ name: 'BMI', unit: 'kg/m²', key: 'bmi' });
  if (data.weights.length) {
    for (const metric of metrics) {
      const chart = element('div');
      chart.append(element('h3', '', metric.name));
      const plot = element('div');
      renderChart(plot, {
        ...metric, records: data.weights.map(entry => ({
          date: entry.date, result: String(entry[metric.key]), unit: metric.unit, value: entry[metric.key]
        }))
      }, true, true);
      chart.append(plot);
      byId('weightCharts').append(chart);
    }
  }
  const weightCells = entry => [
    entry.date, entry.kg, ...(hasBmi ? [entry.bmi == null ? '—' : entry.bmi.toFixed(1)] : []), entry.notes || '—',
    ...(!snapshot.demo ? [familyEdit('weight', entry.index, '編輯 ' + entry.date + ' 的體重 ' + entry.kg + ' kg')] : [])
  ];
  renderRows('weightRows', [...data.weights].reverse(), 3 + Number(hasBmi) + Number(!snapshot.demo), weightCells, '尚無體重紀錄');

  const medicationCells = entry => [
    entry.name, [entry.dose, entry.frequency].filter(Boolean).join('／') || '—',
    entry.start + ' ～ ' + (entry.end || '持續中'),
    [entry.purpose, entry.physician && ('醫師：' + entry.physician), entry.notes].filter(Boolean).join('\n') || '—',
    ...(!snapshot.demo ? [familyEdit('medication', entry.index, '編輯 ' + entry.name + '（' + entry.start + '）')] : [])
  ];
  const medicationColumns = snapshot.demo ? 4 : 5;
  renderRows('currentMedicationRows', data.medications.filter(entry => entry.current), medicationColumns, medicationCells, '目前沒有用藥紀錄');
  renderRows('allMedicationRows', data.medications, medicationColumns, medicationCells, '尚無用藥紀錄');
  for (const heading of document.querySelectorAll('.family-edit')) heading.hidden = snapshot.demo;
}

function renderProfile(snapshot) {
  version = snapshot.version;
  records = snapshot.records.sort((a, b) => b.date.localeCompare(a.date));
  byId('profileName').textContent = snapshot.name;
  byId('notice').textContent = snapshot.notice || '';
  byId('notice').hidden = !snapshot.notice;
  renderPersonal(snapshot);
  for (const button of document.querySelectorAll('[data-command="import"],[data-command="add"]'))
    button.hidden = snapshot.demo;
  byId('dashboardApp').querySelector('[data-command="ai"]').hidden = snapshot.masked || snapshot.demo;
  byId('blank').hidden = records.length !== 0;
  byId('healthData').hidden = records.length === 0;
  byId('sectionLinks').hidden = records.length === 0;
  if (records.length === 0) return;
  const attention = records.filter(record => record.category !== '血液檢查' && ['follow', 'abnormal'].includes(statusTone(record)))
    .sort((a, b) => attentionPriority(a) - attentionPriority(b));
  byId('recordCount').textContent = records.length;
  byId('attentionCount').textContent = attention.length;
  const first = records.at(-1).date.slice(0, 4), last = records[0].date.slice(0, 4);
  byId('period').textContent = first === last ? first : first + '–' + last;
  renderRows('activityRows', records, 4, compactCells, '尚無檢查活動');
  renderRows('attentionRows', attention, 4, compactCells, '沒有標記為異常或追蹤的非血液檢查');
  const category = byId('category'), previous = category.value;
  const categories = [...new Set(records.map(record => record.category))];
  category.replaceChildren(new Option('全部類別', ''), ...categories.map(label => new Option(label)));
  category.value = categories.includes(previous) ? previous : '';
  renderArchive();
  renderActivity();
  renderTimeline();
  renderTrends();
}

const profileNameField = byId('newProfileName');
const profileForm = byId('profileForm');
const newProfile = byId('newProfile');
const profileError = byId('newProfileError');
let firstProfile = false;

function showProfileForm(open) {
  profileForm.hidden = !open;
  newProfile.hidden = open || firstProfile;
  newProfile.setAttribute('aria-expanded', String(open));
  if (open) profileNameField.focus();
  else newProfile.focus();
}

function renderPicker(snapshot) {
  version = snapshot.version;
  const heading = byId('pickerHeading');
  const grid = byId('profileGrid');
  firstProfile = snapshot.profiles.length === 0;
  const showForm = firstProfile || !!snapshot.error;
  heading.textContent = firstProfile ? '建立健康檔案' : '選擇健康檔案';
  byId('newProfileHeading').hidden = firstProfile;
  byId('cancelProfile').hidden = firstProfile;
  profileError.textContent = snapshot.error || '';
  profileError.hidden = !snapshot.error;
  profileNameField.setAttribute('aria-invalid', String(!!snapshot.error));
  if (!snapshot.error) profileNameField.value = '';
  grid.replaceChildren();
  grid.hidden = firstProfile;
  snapshot.profiles.forEach((name, index) => {
    const card = element('button', 'profile-card');
    card.type = 'button';
    card.innerHTML = '<span class="profile-avatar" aria-hidden="true"><svg viewBox="0 0 24 24"><circle cx="12" cy="8" r="3.5"/><path d="M5 20v-2a4 4 0 0 1 4-4h6a4 4 0 0 1 4 4v2"/></svg></span><span></span><svg class="profile-arrow" viewBox="0 0 24 24" aria-hidden="true"><path d="m9 5 7 7-7 7"/></svg>';
    card.children[1].textContent = name;
    card.addEventListener('click', () => send('open:' + index));
    const entry = element('div', 'profile-entry');
    const actions = element('div', 'profile-entry-actions');
    for (const [label, command, className] of [
      ['重新命名', 'rename-profile', 'profile-rename'],
      ['刪除', 'delete-profile', 'profile-delete']
    ]) {
      const button = element('button', className, label);
      button.type = 'button';
      button.setAttribute('aria-label', label + '「' + name + '」');
      button.addEventListener('click', () => send(command + ':' + index));
      actions.append(button);
    }
    entry.append(card, actions);
    grid.append(entry);
  });
  showProfileForm(showForm);
  if (!showForm) heading.focus();
}

newProfile.addEventListener('click', () => showProfileForm(true));
byId('cancelProfile').addEventListener('click', () => {
  profileNameField.value = '';
  profileError.hidden = true;
  profileNameField.setAttribute('aria-invalid', 'false');
  showProfileForm(false);
});
profileForm.addEventListener('submit', event => {
  event.preventDefault();
  send('create:' + profileNameField.value);
});

document.addEventListener('click', event => {
  const button = event.target.closest('[data-command]');
  if (button) send(button.dataset.command);
});
byId('category').addEventListener('change', renderArchive);
byId('home').addEventListener('click', () => window.scrollTo({ top: 0 }));
byId('metricDialog').addEventListener('click', event => { if (event.target === byId('metricDialog')) event.target.close(); });
if (bridge) {
  byId('launchStatus').textContent = '正在開啟個人健康 CV…';
  bridge.addEventListener('message', event => {
    const snapshot = event.data;
    const wasPicker = !byId('profilePicker').hidden;
    byId('launchMessage').hidden = true;
    byId('profilePicker').hidden = !snapshot.picker;
    byId('dashboardApp').hidden = !!snapshot.picker;
    if (snapshot.picker) {
      const metricDialog = byId('metricDialog');
      if (metricDialog.open) metricDialog.close();
      records = [];
      byId('profileName').textContent = '';
      byId('bmiBasis').textContent = '';
      byId('medicationHistory').open = false;
      byId('category').replaceChildren();
      for (const id of ['activityRows', 'attentionRows', 'archiveRows', 'timeline', 'charts', 'core', 'activityChart', 'metricChart',
        'metricRows', 'metricTitle', 'recordCount', 'attentionCount', 'period', 'notice', ...familyContent])
        byId(id).replaceChildren();
      renderPicker(snapshot);
    }
    else {
      renderProfile(snapshot);
      if (wasPicker) byId('profileName').focus();
    }
    send('rendered');
  });
  send('ready');
}
