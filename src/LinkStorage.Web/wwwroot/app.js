'use strict';

const PEOPLE_FILTERS = [
  ['lastName', 'Last name', 'text', '', '👤'],
  ['firstName', 'First name', 'text', '', '👤'],
  ['middleName', 'Middle name', 'text', '', '👤'],
  ['birthPlace', 'Birth place', 'text', '', '📍'],
  ['nationality', 'Nationality', 'text', '', '🌍'],
  ['citizenship', 'Citizenship', 'text', '', '🛂'],
  ['gender', 'Gender', 'text', '', '🚻'],
  ['birthDateFrom', 'Born from', 'date', '', '📅'],
  ['birthDateTo', 'Born to', 'date', '', '📅']
];

const state = {
  view: 'search',
  types: [],
  tags: [],
  people: [],
  topics: [],
  lists: [],
  links: [],
  professionSchemas: {},
  search: { params: new URLSearchParams({ page: '1', pageSize: '20' }), result: null },
  peopleSearch: { params: new URLSearchParams({ page: '1', pageSize: '20' }), result: null },
  peopleFilterFields: [],
  attributeFilters: [],
  peopleMode: localStorage.getItem('linkstorage.peopleMode') || 'medium',
  expandedPersonIds: new Set(),
  selectedListId: null,
  listDetail: null,
  selectedPersonId: null,
  personDetail: null,
  updates: null,
  backup: null,
  restarting: false,
  backupRestarting: false,
  serverOnline: true
};

const VIEWS = [
  ['search', '🔍', 'Search links'],
  ['links', '🔗', 'Links'],
  ['lists', '📚', 'Reading lists'],
  ['people', '👥', 'People'],
  ['taxonomy', '🏷️', 'Taxonomy'],
  ['settings', '⚙️', 'Settings']
];

const UPDATE_CHECK_MODES = [
  ['manual', 'Manual only'],
  ['startup', 'On startup'],
  ['interval', 'At an interval']
];

const BACKUP_SECRET_MASK = '********';

const BACKUP_PROVIDER_META = {
  github: {
    label: 'GitHub',
    rootLabel: 'Repository folder',
    settings: [
      ['Owner', 'Repository owner'],
      ['Repo', 'Repository name'],
      ['Branch', 'Branch']
    ]
  },
  yandex: {
    label: 'Yandex Disk',
    rootLabel: 'Yandex Disk folder',
    settings: []
  },
  local: {
    label: 'Local folder',
    rootLabel: 'Local backup folder',
    settings: []
  }
};

const DEFAULT_BACKUP_PROVIDERS = [
  {
    id: 'github',
    enabled: false,
    root: 'linkstorage',
    token: '',
    settings: { Owner: '', Repo: '', Branch: 'main' }
  },
  { id: 'yandex', enabled: false, root: '/LinkStorage', token: '', settings: {} },
  { id: 'local', enabled: false, root: '.vault/local', token: '', settings: {} }
];

const TAXONOMY = {
  types: { label: 'Link types', path: '/api/link-types', singular: 'link type' },
  tags: { label: 'Tags', path: '/api/tags', singular: 'tag' },
  topics: { label: 'Topics', path: '/api/topics', singular: 'topic' }
};

const LIST_CREATE = {
  tagIds: { stateKey: 'tags', path: '/api/tags', singular: 'tag', icon: '🏷️' },
  linkTypeIds: { stateKey: 'types', path: '/api/link-types', singular: 'link type', icon: '🔤' },
  topicIds: { stateKey: 'topics', path: '/api/topics', singular: 'topic', icon: '💬' },
  personIds: { stateKey: 'people', path: '/api/people', singular: 'person', icon: '👤', person: true }
};

const PEOPLE_MODES = [
  ['list', '📋', 'List'],
  ['small', '🔲', 'Small cards'],
  ['medium', '🗂️', 'Medium cards']
];

const viewEl = document.getElementById('view');
const navEl = document.getElementById('nav');
const updateBannerEl = document.getElementById('update-banner');
const serverStatusEl = document.getElementById('server-status');
const modalRoot = document.getElementById('modal-root');
const toastsEl = document.getElementById('toasts');

let clipboardImageHandler = null;
let imagePreviewUrl = null;
let notifiedUpdateVersion = '';
let updatePollTimer = null;
let backupPollTimer = null;
let connectionPollTimer = null;

document.addEventListener('paste', event => clipboardImageHandler?.(event));
window.addEventListener('offline', () => setServerOnline(false));
window.addEventListener('online', checkServerConnection);
document.addEventListener('visibilitychange', () => {
  if (!document.hidden) {
    checkServerConnection();
  }
});

function esc(value) {
  return String(value ?? '').replace(/[&<>"']/g, char => ({
    '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;'
  })[char]);
}

function extractHashtags(text) {
  const tags = [];
  const seen = new Set();
  for (const match of String(text ?? '').matchAll(/(^|[^\p{L}\p{N}_\/])#([\p{L}\p{N}_]{1,50})/gu)) {
    const tag = match[2];
    const key = tag.toLowerCase();
    if (!seen.has(key)) {
      seen.add(key);
      tags.push(tag);
    }
  }
  return tags;
}

function entityName(item) {
  return item.fullName || item.name || '';
}

function personName(person) {
  return person.fullName || [person.firstName, person.lastName].filter(Boolean).join(' ');
}

function personInitials(person) {
  return [person.firstName, person.lastName]
    .filter(Boolean).slice(0, 2).map(part => part[0]).join('').toUpperCase();
}

function personAvatar(person, className = 'avatar') {
  return person.photoPath
    ? `<img class="${className}" src="${esc(person.photoPath)}" alt="${esc(personName(person))}">`
    : `<div class="${className}">${esc(personInitials(person))}</div>`;
}

function personAvatarButton(person, className = 'avatar') {
  const label = `Open ${personName(person)}`;
  return `<button type="button" class="avatar-button" data-action="open-person" data-id="${person.id}" title="${esc(label)}" aria-label="${esc(label)}">${personAvatar(person, className)}</button>`;
}

function capitalize(value) {
  const text = String(value ?? '');
  return text ? text.charAt(0).toUpperCase() + text.slice(1) : text;
}

function personAge(person) {
  if (!person.birthDate) {
    return null;
  }
  const birth = new Date(`${person.birthDate}T00:00:00`);
  if (Number.isNaN(birth.getTime())) {
    return null;
  }
  const end = person.deathDate
    ? new Date(`${person.deathDate}T00:00:00`)
    : new Date();
  let age = end.getFullYear() - birth.getFullYear();
  const monthDelta = end.getMonth() - birth.getMonth();
  if (monthDelta < 0 || (monthDelta === 0 && end.getDate() < birth.getDate())) {
    age--;
  }
  return age >= 0 ? age : null;
}

function personLinksFor(personId) {
  return state.links.filter(link => link.people.some(person => person.id === personId));
}

function formatDate(value) {
  if (!value) {
    return '—';
  }
  const date = new Date(`${value}T00:00:00`);
  return Number.isNaN(date.getTime()) ? esc(value) : date.toLocaleDateString();
}

function formatMeasure(value, unit) {
  return value == null ? '—' : `${value} ${unit}`;
}

function numberOrNull(value) {
  const text = String(value ?? '').trim();
  return text === '' ? null : Number(text);
}

function dateOrNull(value) {
  const text = String(value ?? '').trim();
  return text === '' ? null : text;
}

async function api(path, options = {}) {
  const init = { method: options.method || 'GET', headers: {} };
  if (options.form) {
    init.body = options.form;
  } else if (options.body !== undefined) {
    init.headers['Content-Type'] = 'application/json';
    init.body = JSON.stringify(options.body);
  }

  let response;
  try {
    response = await fetch(path, init);
  } catch (error) {
    setServerOnline(false);
    throw error;
  }
  setServerOnline(true);

  if (!response.ok) {
    let message = `Request failed (${response.status})`;
    try {
      const data = await response.json();
      message = data.error || data.title || message;
    } catch (_) {
      // Keep the status-based message.
    }
    throw new Error(message);
  }

  return response.status === 204 ? null : response.json();
}

function renderServerStatus() {
  if (!serverStatusEl) {
    return;
  }
  const online = state.serverOnline;
  const label = online ? 'Server connected' : 'Server unavailable';
  serverStatusEl.classList.toggle('online', online);
  serverStatusEl.classList.toggle('offline', !online);
  serverStatusEl.title = label;
  serverStatusEl.setAttribute('aria-label', label);
}

function setServerOnline(online) {
  if (state.serverOnline === online) {
    return;
  }
  state.serverOnline = online;
  renderServerStatus();
}

async function checkServerConnection() {
  try {
    await fetch('/api/health', { cache: 'no-store' });
    setServerOnline(true);
  } catch (_) {
    setServerOnline(false);
  }
}

function toast(message, kind = 'info') {
  const node = document.createElement('div');
  node.className = `toast ${kind}`;
  node.textContent = message;
  toastsEl.append(node);
  setTimeout(() => node.remove(), 3600);
}

function formatDateTime(value) {
  if (!value) {
    return 'Never';
  }
  const date = new Date(value);
  return Number.isNaN(date.getTime()) ? value : date.toLocaleString();
}

function updateBannerInfo(status) {
  if (!status) {
    return null;
  }
  const version = status.release?.version || '';
  if (state.restarting || status.install?.scheduled || status.install?.inProgress) {
    return { icon: '⏳', text: `Installing${version ? ` v${version}` : ' update'}…` };
  }
  if (status.download?.inProgress) {
    const percent = Math.round((status.download.progress || 0) * 100);
    return { icon: '⬇️', text: `Downloading update${percent ? ` ${percent}%` : ''}` };
  }
  if (status.download?.succeeded && status.download?.version && status.check?.updateAvailable) {
    return { icon: '✅', text: `Update v${status.download.version} ready` };
  }
  if (status.check?.updateAvailable && version) {
    return { icon: '⬆️', text: `New version v${version} available` };
  }
  return null;
}

function renderUpdateBanner() {
  if (!updateBannerEl) {
    return;
  }
  const info = updateBannerInfo(state.updates);
  if (!info) {
    updateBannerEl.hidden = true;
    updateBannerEl.innerHTML = '';
    return;
  }
  const label = `${info.text}. Open update settings`;
  updateBannerEl.hidden = false;
  updateBannerEl.innerHTML = `<button type="button" class="update-banner-button" data-action="nav" data-view="settings" title="${esc(label)}" aria-label="${esc(label)}">${uiIcon(info.icon)} <span>${esc(info.text)}</span></button>`;
}

function maybeNotifyUpdate(status) {
  if (!status || !status.check?.updateAvailable || !status.release) {
    return;
  }
  if (!status.settings?.notificationsEnabled) {
    return;
  }
  if (!('Notification' in window) || Notification.permission !== 'granted') {
    return;
  }
  const version = status.release.version;
  if (!version || notifiedUpdateVersion === version) {
    return;
  }
  notifiedUpdateVersion = version;
  try {
    const note = new Notification(`LinkStorage ${version} is available`, {
      body: status.release.name || 'A new version is available. Open Settings to install it.',
      icon: '/icon.ico',
      tag: `linkstorage-update-${version}`
    });
    note.onclick = () => {
      window.focus();
      note.close();
    };
  } catch (_) {
    // Browser notifications can be unavailable in some contexts.
  }
}

function updateStatusHtml(status) {
  if (!status) {
    return '<p class="hint">Loading update status…</p>';
  }
  const check = status.check;
  const release = status.release;
  const download = status.download;
  const install = status.install;
  const parts = [];

  parts.push(`<div class="update-status-head">
    <div class="update-version"><small>Current version</small><strong>v${esc(status.currentVersion || '0.0.0')}</strong></div>
    <div class="update-actions">
      ${iconButton('check-updates', '🔄', 'Check for updates', check.inProgress ? 'disabled' : '', 'btn primary')}
      ${check.updateAvailable && release ? iconButton('download-update', '⬇️', 'Download update', download.inProgress ? 'disabled' : '', 'btn') : ''}
      ${check.updateAvailable && download.succeeded ? iconButton('install-update', '🚀', 'Install update and restart', install.inProgress || state.restarting ? 'disabled' : '', 'btn primary') : ''}
    </div>
  </div>`);
  parts.push(`<p class="update-message">${esc(check.message || 'No update check has been performed yet.')}</p>`);
  parts.push(`<p class="hint">Last checked: ${esc(formatDateTime(check.lastCheckedAt))}</p>`);

  if (release && check.updateAvailable) {
    parts.push(`<div class="update-release">
      <div class="update-release-head">
        <strong>v${esc(release.version)} · ${esc(release.name || release.tagName)}</strong>
        ${release.htmlUrl ? `<a href="${esc(release.htmlUrl)}" target="_blank" rel="noopener noreferrer">Release page</a>` : ''}
      </div>
      ${release.notes ? `<pre class="release-notes">${esc(release.notes)}</pre>` : ''}
    </div>`);
  }
  if (download.inProgress) {
    const percent = Math.round((download.progress || 0) * 100);
    parts.push(`<div class="progress update-progress"><span style="width:${percent}%"></span></div>`);
  }
  if (download.error) {
    parts.push(`<p class="update-error">${esc(download.error)}</p>`);
  }
  if (download.succeeded && download.filePath) {
    parts.push(`<p class="hint">Downloaded to ${esc(download.filePath)}</p>`);
  }
  if (install.error) {
    parts.push(`<p class="update-error">${esc(install.error)}</p>`);
  }
  if (install.message || install.scheduled) {
    parts.push(`<p class="hint">${esc(install.message || 'Installing update and restarting…')}</p>`);
  }
  return parts.join('');
}

function renderUpdateStatus() {
  const container = document.getElementById('update-status');
  if (container) {
    container.innerHTML = updateStatusHtml(state.updates);
  }
}

function applyUpdateStatus(status) {
  state.updates = status;
  maybeNotifyUpdate(status);
  renderUpdateBanner();
  if (state.view === 'settings') {
    renderUpdateStatus();
  }
}

async function fetchUpdateStatus() {
  try {
    state.updates = await api('/api/updates');
  } catch (_) {
    // Keep the previous status when the server is restarting or unreachable.
  }
  return state.updates;
}

async function pollUpdates() {
  if (state.restarting) {
    return;
  }
  const previous = JSON.stringify(state.updates);
  await fetchUpdateStatus();
  if (!state.updates) {
    return;
  }
  const changed = previous !== JSON.stringify(state.updates);
  maybeNotifyUpdate(state.updates);
  renderUpdateBanner();
  if (state.view === 'settings' && changed) {
    renderUpdateStatus();
  }
}

async function waitForRestart() {
  await new Promise(resolve => setTimeout(resolve, 1500));
  for (let attempt = 0; attempt < 120; attempt++) {
    try {
      const response = await fetch('/api/updates', { cache: 'no-store' });
      if (response.ok) {
        setServerOnline(true);
        const status = await response.json();
        if (status.install && !status.install.scheduled) {
          location.reload();
          return;
        }
      } else {
        setServerOnline(false);
      }
    } catch (_) {
      setServerOnline(false);
      // The server is still restarting.
    }
    await new Promise(resolve => setTimeout(resolve, 1500));
  }
  state.restarting = false;
  toast('The app did not restart in time. Reload the page manually.', 'error');
  renderUpdateBanner();
}

function backupProviderMeta(provider) {
  const id = String(provider?.id || '').trim().toLowerCase();
  return BACKUP_PROVIDER_META[id] || {
    label: id ? id.charAt(0).toUpperCase() + id.slice(1) : 'Provider',
    rootLabel: 'Root folder',
    settings: []
  };
}

function getBackupProviderSetting(provider, key) {
  const entry = Object.entries(provider?.settings || {})
    .find(([name]) => name.toLowerCase() === key.toLowerCase());
  return entry ? entry[1] : '';
}

function backupProviderSettingKeys(provider) {
  const keys = backupProviderMeta(provider).settings.map(([key]) => key);
  for (const key of Object.keys(provider?.settings || {})) {
    if (!keys.some(existing => existing.toLowerCase() === key.toLowerCase())) {
      keys.push(key);
    }
  }
  return keys;
}

function backupProviderHtml(provider) {
  const meta = backupProviderMeta(provider);
  const id = String(provider?.id || '').trim().toLowerCase();
  const base = `backup-provider-${id}`;
  const enabledId = `${base}-enabled`;
  const rootId = `${base}-root`;
  const tokenId = `${base}-token`;
  const settingFields = backupProviderSettingKeys(provider).map(key => {
    const known = meta.settings.find(([name]) => name.toLowerCase() === key.toLowerCase());
    const label = known ? known[1] : key;
    const inputId = `${base}-setting-${key.toLowerCase().replace(/[^a-z0-9]+/g, '-')}`;
    return `<div class="field">
      <label for="${esc(inputId)}">${esc(label)}</label>
      <input id="${esc(inputId)}" type="text" maxlength="500" data-role="backup-provider-setting" data-setting-key="${esc(key)}" value="${esc(getBackupProviderSetting(provider, key))}" title="${esc(label)}" aria-label="${esc(label)}">
    </div>`;
  }).join('');
  return `<fieldset class="backup-provider" data-role="backup-provider" data-provider-id="${esc(id)}">
    <legend>
      <label class="checkbox-row" for="${esc(enabledId)}">
        <input id="${esc(enabledId)}" type="checkbox" data-role="backup-provider-enabled" ${provider?.enabled ? 'checked' : ''} title="Enable ${esc(meta.label)} provider" aria-label="Enable ${esc(meta.label)} provider">
        ${esc(meta.label)}
      </label>
    </legend>
    <div class="form-grid">
      <div class="field">
        <label for="${esc(rootId)}">${esc(meta.rootLabel)}</label>
        <input id="${esc(rootId)}" type="text" maxlength="500" data-role="backup-provider-root" value="${esc(provider?.root || '')}" title="${esc(meta.rootLabel)}" aria-label="${esc(meta.rootLabel)}">
      </div>
      <div class="field">
        <label for="${esc(tokenId)}">Access token</label>
        <input id="${esc(tokenId)}" type="password" maxlength="2000" autocomplete="new-password" data-role="backup-provider-token" value="${esc(provider?.token || '')}" title="${esc(meta.label)} access token" aria-label="${esc(meta.label)} access token">
      </div>
    </div>
    ${settingFields ? `<div class="form-grid">${settingFields}</div>` : ''}
  </fieldset>`;
}

function backupStatusHtml(status) {
  if (!status) {
    return '<p class="hint">Loading backup status…</p>';
  }
  const settings = status.settings || {};
  const providers = Array.isArray(settings.providers) ? settings.providers : [];
  const enabledProviders = providers.filter(provider => provider.enabled).length;
  const restoreDisabled = !status.enabled || status.restoreInProgress || status.restartScheduled || state.backupRestarting ? 'disabled' : '';
  const parts = [];
  parts.push(`<div class="backup-status-head">
    <div class="update-version">
      <small>Backups</small>
      <strong>${status.enabled ? 'Enabled' : 'Disabled'}</strong>
    </div>
    <div class="update-actions">
      ${iconButton('restore-backup', '📥', 'Restore backup', restoreDisabled, 'btn danger')}
    </div>
  </div>`);
  parts.push(`<p class="hint">Copies: ${esc(settings.copies ?? 0)} · Enabled providers: ${enabledProviders} · Throttle: ${esc(settings.throttleIntervalMinutes ?? 10)} min</p>`);
  if (!status.enabled) {
    parts.push('<p class="hint">Backups are disabled. Set copies above 0, enable at least one provider, and configure encryption to enable them.</p>');
  }
  if (status.backupInProgress) {
    parts.push('<p class="hint">Backup in progress…</p>');
  }
  if (status.pendingChanges) {
    parts.push('<p class="hint">Pending changes will be included in the next allowed backup.</p>');
  }
  if (status.restoreInProgress || status.restartScheduled || state.backupRestarting) {
    const message = status.restartScheduled || state.backupRestarting
      ? 'Backup restored. Restarting LinkStorage…'
      : 'Restore in progress…';
    parts.push(`<p class="hint">${esc(message)}</p>`);
  }
  const backupResult = status.lastBackupSucceeded === true
    ? ' — succeeded'
    : status.lastBackupSucceeded === false ? ' — failed' : '';
  parts.push(`<p class="hint">Last backup: ${esc(formatDateTime(status.lastBackupAt))}${backupResult}</p>`);
  if (status.lastBackupError) {
    parts.push(`<p class="update-error">${esc(status.lastBackupError)}</p>`);
  }
  const restoreResult = status.lastRestoreSucceeded === true
    ? ' — succeeded'
    : status.lastRestoreSucceeded === false ? ' — failed' : '';
  parts.push(`<p class="hint">Last restore: ${esc(formatDateTime(status.lastRestoreAt))}${restoreResult}</p>`);
  if (status.lastRestoreError) {
    parts.push(`<p class="update-error">${esc(status.lastRestoreError)}</p>`);
  }
  if (status.settingsFilePath) {
    parts.push(`<p class="hint">Settings file: ${esc(status.settingsFilePath)}</p>`);
  }
  return parts.join('');
}

function renderBackupStatus() {
  const container = document.getElementById('backup-status');
  if (container) {
    container.innerHTML = backupStatusHtml(state.backup);
  }
}

function renderBackupSettingsForm(backup) {
  const settings = backup?.settings || {
    copies: 0,
    throttleIntervalMinutes: 10,
    vaultId: 'linkstorage',
    statePath: '.vault/state.json',
    pendingWritesPath: '.vault/pending.json',
    stagingPath: '.vault/staging',
    encryptionKey: '',
    encryptionPassphrase: '',
    encryptionSalt: '',
    providers: DEFAULT_BACKUP_PROVIDERS
  };
  const providers = Array.isArray(settings.providers) && settings.providers.length
    ? settings.providers
    : DEFAULT_BACKUP_PROVIDERS;
  return `<form id="backup-settings-form" class="settings-form" novalidate>
    <div id="backup-form-errors" class="form-errors" role="alert" hidden></div>
    <div class="form-grid">
      <div class="field">
        <label for="backup-copies">Copies</label>
        <input id="backup-copies" name="copies" type="number" min="0" max="10" step="1" value="${esc(settings.copies)}" title="Backup copies" aria-label="Backup copies">
        <p class="hint">0 disables backups; 1-10 cannot exceed the enabled providers.</p>
      </div>
      <div class="field">
        <label for="backup-throttle">Throttle interval (minutes)</label>
        <input id="backup-throttle" name="throttleIntervalMinutes" type="number" min="1" max="10080" step="1" value="${esc(settings.throttleIntervalMinutes)}" title="Backup throttle interval in minutes" aria-label="Backup throttle interval in minutes">
        <p class="hint">Default 10 minutes between backups.</p>
      </div>
      <div class="field">
        <label for="backup-vault-id">Vault ID</label>
        <input id="backup-vault-id" name="vaultId" type="text" maxlength="200" value="${esc(settings.vaultId || '')}" title="Vault ID" aria-label="Vault ID">
      </div>
    </div>
    <div class="form-grid">
      <div class="field">
        <label for="backup-state-path">State path</label>
        <input id="backup-state-path" name="statePath" type="text" maxlength="500" value="${esc(settings.statePath || '')}" title="State path" aria-label="State path">
      </div>
      <div class="field">
        <label for="backup-pending-path">Pending writes path</label>
        <input id="backup-pending-path" name="pendingWritesPath" type="text" maxlength="500" value="${esc(settings.pendingWritesPath || '')}" title="Pending writes path" aria-label="Pending writes path">
      </div>
      <div class="field">
        <label for="backup-staging-path">Staging path</label>
        <input id="backup-staging-path" name="stagingPath" type="text" maxlength="500" value="${esc(settings.stagingPath || '')}" title="Staging path" aria-label="Staging path">
      </div>
    </div>
    <div class="form-grid">
      <div class="field">
        <label for="backup-encryption-key">Encryption key (base64, 32 bytes)</label>
        <input id="backup-encryption-key" name="encryptionKey" type="password" maxlength="2000" autocomplete="new-password" value="${esc(settings.encryptionKey || '')}" title="Encryption key" aria-label="Encryption key">
      </div>
      <div class="field">
        <label for="backup-encryption-passphrase">Encryption passphrase</label>
        <input id="backup-encryption-passphrase" name="encryptionPassphrase" type="password" maxlength="2000" autocomplete="new-password" value="${esc(settings.encryptionPassphrase || '')}" title="Encryption passphrase" aria-label="Encryption passphrase">
      </div>
      <div class="field">
        <label for="backup-encryption-salt">Encryption salt (base64)</label>
        <input id="backup-encryption-salt" name="encryptionSalt" type="password" maxlength="2000" autocomplete="new-password" value="${esc(settings.encryptionSalt || '')}" title="Encryption salt" aria-label="Encryption salt">
      </div>
    </div>
    <p class="hint">Secrets are masked as ${esc(BACKUP_SECRET_MASK)} in this form and in API responses. Keep a masked value to keep the saved secret, or clear the field to remove it. Configure an encryption key, or a passphrase with a salt, when backups are enabled.</p>
    <div class="backup-providers">
      ${providers.map(backupProviderHtml).join('')}
    </div>
    <div class="form-actions">${submitButton('💾', 'Save backup settings', 'btn primary')}</div>
  </form>`;
}

function setBackupErrors(messages) {
  const box = document.getElementById('backup-form-errors');
  if (!box) {
    return;
  }
  const list = (messages || []).filter(Boolean);
  if (!list.length) {
    box.hidden = true;
    box.innerHTML = '';
    return;
  }
  box.hidden = false;
  box.innerHTML = list.map(message => `<p>${esc(message)}</p>`).join('');
}

function parseWholeNumber(value) {
  const text = String(value ?? '').trim();
  return /^-?\d+$/.test(text) ? Number(text) : NaN;
}

function readBackupForm(form) {
  const value = name => (form.querySelector(`[name="${name}"]`)?.value ?? '').trim();
  const providers = Array.from(form.querySelectorAll('[data-role="backup-provider"]')).map(block => {
    const settings = {};
    for (const input of block.querySelectorAll('[data-role="backup-provider-setting"]')) {
      settings[input.dataset.settingKey] = input.value.trim();
    }
    return {
      id: block.dataset.providerId,
      enabled: block.querySelector('[data-role="backup-provider-enabled"]').checked,
      root: block.querySelector('[data-role="backup-provider-root"]').value.trim(),
      token: block.querySelector('[data-role="backup-provider-token"]').value.trim(),
      settings
    };
  });
  return {
    copiesInput: value('copies'),
    throttleInput: value('throttleIntervalMinutes'),
    vaultId: value('vaultId'),
    statePath: value('statePath'),
    pendingWritesPath: value('pendingWritesPath'),
    stagingPath: value('stagingPath'),
    encryptionKey: value('encryptionKey'),
    encryptionPassphrase: value('encryptionPassphrase'),
    encryptionSalt: value('encryptionSalt'),
    providers
  };
}

function base64DecodedLength(value) {
  if (!/^[A-Za-z0-9+/]*={0,2}$/.test(value) || value.length % 4 !== 0) {
    return -1;
  }
  try {
    return atob(value).length;
  } catch (_) {
    return -1;
  }
}

function validateBackupSettings(values) {
  const errors = [];
  const copies = parseWholeNumber(values.copiesInput);
  if (!Number.isInteger(copies) || copies < 0 || copies > 10) {
    errors.push('Copies must be a whole number between 0 and 10.');
  }
  const throttle = parseWholeNumber(values.throttleInput);
  if (!Number.isInteger(throttle) || throttle < 1 || throttle > 10080) {
    errors.push('Throttle interval must be a whole number between 1 and 10080 minutes.');
  }

  const hasKey = values.encryptionKey.length > 0;
  const hasPassphrase = values.encryptionPassphrase.length > 0;
  const hasSalt = values.encryptionSalt.length > 0;
  if (hasKey && values.encryptionKey !== BACKUP_SECRET_MASK &&
      base64DecodedLength(values.encryptionKey) !== 32) {
    errors.push('Encryption key must be a base64-encoded 32-byte key.');
  }
  if (hasSalt && values.encryptionSalt !== BACKUP_SECRET_MASK &&
      base64DecodedLength(values.encryptionSalt) < 0) {
    errors.push('Encryption salt must be base64-encoded random bytes.');
  }

  if (Number.isInteger(copies) && copies > 0) {
    if (!values.vaultId) {
      errors.push('Vault ID is required when backups are enabled.');
    }
    if (!values.statePath || !values.pendingWritesPath || !values.stagingPath) {
      errors.push('State path, pending writes path and staging path are required when backups are enabled.');
    }
    const enabledProviders = values.providers.filter(provider => provider.enabled);
    if (!enabledProviders.length) {
      errors.push('Enable at least one backup provider when copies is greater than 0.');
    } else if (copies > enabledProviders.length) {
      errors.push('Copies cannot exceed the number of enabled backup providers.');
    }
    if (!hasKey && !(hasPassphrase && hasSalt)) {
      errors.push('Configure an encryption key, or an encryption passphrase with a salt, when backups are enabled.');
    }
    for (const provider of enabledProviders) {
      if (provider.id === 'github' &&
          (!getBackupProviderSetting(provider, 'Owner') || !getBackupProviderSetting(provider, 'Repo'))) {
        errors.push('The GitHub provider requires Repository owner and Repository name when enabled.');
      }
      if (provider.id === 'local' && !provider.root) {
        errors.push('The Local folder provider requires a backup folder when enabled.');
      }
    }
  }
  return errors;
}

function backupSettingsPayload(values) {
  return {
    copies: parseWholeNumber(values.copiesInput),
    throttleIntervalMinutes: parseWholeNumber(values.throttleInput),
    vaultId: values.vaultId,
    statePath: values.statePath,
    pendingWritesPath: values.pendingWritesPath,
    stagingPath: values.stagingPath,
    encryptionKey: values.encryptionKey,
    encryptionPassphrase: values.encryptionPassphrase,
    encryptionSalt: values.encryptionSalt,
    providers: values.providers
  };
}

async function fetchBackupStatus() {
  try {
    state.backup = await api('/api/backup');
  } catch (_) {
    // Keep the previous status when the server is restarting or unreachable.
  }
  return state.backup;
}

async function pollBackupStatus() {
  if (state.restarting || state.backupRestarting || state.view !== 'settings') {
    return;
  }
  const previous = JSON.stringify(state.backup);
  await fetchBackupStatus();
  if (!state.backup) {
    return;
  }
  if (previous !== JSON.stringify(state.backup)) {
    renderBackupStatus();
  }
}

async function waitForBackupRestart() {
  await new Promise(resolve => setTimeout(resolve, 1500));
  for (let attempt = 0; attempt < 120; attempt++) {
    try {
      const response = await fetch('/api/backup', { cache: 'no-store' });
      if (response.ok) {
        setServerOnline(true);
        const status = await response.json();
        if (!status.restartScheduled) {
          location.reload();
          return;
        }
      } else {
        setServerOnline(false);
      }
    } catch (_) {
      setServerOnline(false);
    }
    await new Promise(resolve => setTimeout(resolve, 1500));
  }
  state.backupRestarting = false;
  toast('The app did not restart in time. Reload the page manually.', 'error');
  renderBackupStatus();
}

function renderSettings() {
  const status = state.updates;
  const settings = status?.settings || {
    checkMode: 'manual',
    checkIntervalMinutes: 60,
    notificationsEnabled: false,
    downloadFolder: '',
    defaultDownloadFolder: ''
  };
  const intervalHidden = settings.checkMode !== 'interval';
  viewEl.innerHTML = `
    <div class="view-head"><div><h2>Settings</h2><p>Application preferences, updates and backups.</p></div></div>
    <section class="panel settings-section" data-section="updates">
      <h3>${uiIcon('🔄')} Updates</h3>
      <form id="update-settings-form" class="settings-form">
        <div class="form-grid">
          <div class="field">
            <label for="update-check-mode">Check for updates</label>
            <select id="update-check-mode" name="checkMode">
              ${UPDATE_CHECK_MODES.map(([value, label]) => `<option value="${value}" ${settings.checkMode === value ? 'selected' : ''}>${esc(label)}</option>`).join('')}
            </select>
          </div>
          <div class="field" data-role="interval-field" ${intervalHidden ? 'hidden' : ''}>
            <label for="update-interval">Interval (minutes)</label>
            <input id="update-interval" name="checkIntervalMinutes" type="number" min="1" max="10080" step="1" value="${esc(settings.checkIntervalMinutes)}" ${intervalHidden ? 'disabled' : ''}>
          </div>
        </div>
        <label class="checkbox-row toggle-row">
          <input type="checkbox" name="notificationsEnabled" ${settings.notificationsEnabled ? 'checked' : ''}>
          ${uiIcon('🔔')} Show browser notifications about a new version while the app is open
        </label>
        <div class="field">
          <label for="update-download-folder">Update download folder</label>
          <input id="update-download-folder" name="downloadFolder" type="text" maxlength="500" value="${esc(settings.downloadFolder || '')}" placeholder="${esc(settings.defaultDownloadFolder || '')}" title="Update download folder" aria-label="Update download folder">
          <p class="hint">Leave empty to use the default folder: ${esc(settings.defaultDownloadFolder || '')}</p>
        </div>
        <div class="form-actions">${submitButton('⬆️', 'Save update settings', 'btn primary')}</div>
      </form>
      <div id="update-status" class="update-status">${updateStatusHtml(status)}</div>
    </section>
    <section class="panel settings-section" data-section="backup">
      <h3>${uiIcon('☁️')} Backup</h3>
      <div id="backup-status" class="backup-status">${backupStatusHtml(state.backup)}</div>
      ${renderBackupSettingsForm(state.backup)}
    </section>`;
}

function renderNav() {
  navEl.innerHTML = VIEWS.map(([id, icon, label]) =>
    `<button type="button" data-action="nav" data-view="${id}" class="${state.view === id ? 'active' : ''}" title="${esc(label)}" aria-label="${esc(label)}">${uiIcon(icon)}</button>`
  ).join('');
}

async function loadAll() {
  const [types, tags, people, topics, lists, links, professionSchemas] = await Promise.all([
    api('/api/link-types'),
    api('/api/tags'),
    api('/api/people'),
    api('/api/topics'),
    api('/api/reading-lists'),
    api('/api/links'),
    api('/api/professions')
  ]);
  Object.assign(state, { types, tags, people, topics, lists, links, professionSchemas });
  if (!state.lists.some(list => list.id === state.selectedListId)) {
    state.selectedListId = state.lists.length ? state.lists[0].id : null;
    state.listDetail = null;
  }
}

async function loadListDetail(id) {
  state.listDetail = id ? await api(`/api/reading-lists/${id}`) : null;
}

async function runSearch(renderAfter = true) {
  state.search.result = await api(`/api/search?${state.search.params.toString()}`);
  if (renderAfter) {
    render();
  }
}

async function runPeopleSearch(renderAfter = true) {
  state.peopleSearch.result = await api(`/api/people/search?${state.peopleSearch.params.toString()}`);
  if (renderAfter) {
    render();
  }
}

async function loadPersonDetail(id) {
  state.selectedPersonId = id;
  const [person, links] = await Promise.all([
    api(`/api/people/${id}`),
    api(`/api/people/${id}/links`)
  ]);
  state.personDetail = { person, links };
}

async function refresh() {
  await loadAll();
  if (state.selectedListId) {
    await loadListDetail(state.selectedListId);
  }
  if (state.view === 'search') {
    await runSearch(false);
  }
  if (state.view === 'people') {
    await runPeopleSearch(false);
    if (state.selectedPersonId) {
      await loadPersonDetail(state.selectedPersonId);
    }
  }
  render();
}

function render() {
  renderServerStatus();
  renderNav();
  renderUpdateBanner();
  switch (state.view) {
    case 'links': renderLinks(); break;
    case 'lists': renderLists(); break;
    case 'people': renderPeople(); break;
    case 'taxonomy': renderTaxonomy(); break;
    case 'settings': renderSettings(); break;
    default: renderSearch();
  }
}

function paramIds(name, params = state.search.params) {
  return (params.get(name) || '').split(',').filter(Boolean).map(Number);
}

function normalizeListItemName(value) {
  return String(value ?? '').trim().replace(/\s+/g, ' ').toLocaleLowerCase();
}

function sortNamedItems(items) {
  return items.sort((left, right) =>
    entityName(left).localeCompare(entityName(right), undefined, { sensitivity: 'base' }));
}

function checkboxRows(name, items, selected = []) {
  const selectedSet = new Set(selected.map(String));
  return items.map(item => {
    const itemName = entityName(item);
    return `<label class="checkbox-row" data-role="list-item" data-name="${esc(itemName)}"><input type="checkbox" name="${name}" value="${esc(item.id)}" ${selectedSet.has(String(item.id)) ? 'checked' : ''}> ${esc(itemName)}</label>`;
  }).join('');
}

function checkboxGroup(name, label, items, selected = []) {
  const icon = LIST_CREATE[name]?.icon || '🔎';
  const createLabel = `Create ${LIST_CREATE[name]?.singular || 'entry'}`;
  return `<details class="filter-group" data-list-kind="${esc(name)}">
    <summary class="${selected.length ? 'selected' : ''}" data-label="${esc(label)}" data-icon="${esc(icon)}" title="${esc(label)}" aria-label="${esc(label)}">${uiIcon(icon)} ${esc(label)}${selected.length ? ` (${selected.length})` : ''}</summary>
    <div class="checkbox-scroll">
      <div class="list-filter-row">
        <input class="list-filter-input" type="search" data-role="list-filter" placeholder="Filter ${esc(label.toLowerCase())}" title="Filter ${esc(label)}" aria-label="Filter ${esc(label)}" autocomplete="off" spellcheck="false">
        ${iconButton('create-list-item', '➕', createLabel, 'hidden', 'btn small ghost list-create-button')}
      </div>
      <div class="checkbox-items" data-role="list-items">${checkboxRows(name, items, selected)}</div>
      <div class="list-filter-empty" data-role="list-empty" hidden></div>
    </div>
  </details>`;
}

function applyListFilter(group) {
  const input = group.querySelector('[data-role="list-filter"]');
  const createButton = group.querySelector('[data-action="create-list-item"]');
  const empty = group.querySelector('[data-role="list-empty"]');
  const config = LIST_CREATE[group.dataset.listKind];
  const query = normalizeListItemName(input.value);
  let visible = 0;
  let exactMatch = false;

  group.querySelectorAll('[data-role="list-item"]').forEach(row => {
    const name = normalizeListItemName(row.dataset.name);
    const matches = !query || name.includes(query);
    row.hidden = !matches;
    if (matches) {
      visible++;
    }
    if (query && name === query) {
      exactMatch = true;
    }
  });

  createButton.hidden = !query || exactMatch;
  if (!createButton.hidden) {
    const label = `Create ${config?.singular || 'entry'} "${input.value.trim()}"`;
    createButton.title = label;
    createButton.setAttribute('aria-label', label);
  }
  empty.hidden = visible > 0;
  empty.innerHTML = query
    ? `No matches. Use ${uiIcon('➕')} to create "${esc(input.value.trim())}".`
    : 'None available';
}

function updateCheckboxSummary(group) {
  const summary = group.querySelector('summary');
  const count = group.querySelectorAll('[data-role="list-items"] input:checked').length;
  summary.classList.toggle('selected', count > 0);
  summary.innerHTML = `${uiIcon(summary.dataset.icon)} ${esc(summary.dataset.label)}${count ? ` (${count})` : ''}`;
}

function splitPersonName(value) {
  const text = value.trim();
  const comma = text.indexOf(',');
  if (comma >= 0) {
    return {
      firstName: text.slice(comma + 1).trim(),
      lastName: text.slice(0, comma).trim()
    };
  }
  const parts = text.split(/\s+/).filter(Boolean);
  return {
    firstName: parts.slice(0, -1).join(' ') || parts[0] || '',
    lastName: parts.length > 1 ? parts[parts.length - 1] : '—'
  };
}

async function createListItem(button) {
  const group = button.closest('.filter-group');
  const kind = group?.dataset.listKind;
  const config = LIST_CREATE[kind];
  const input = group.querySelector('[data-role="list-filter"]');
  const name = input.value.trim();
  if (!config || !name) {
    return;
  }

  let body = { name };
  if (config.person) {
    const personNameParts = splitPersonName(name);
    if (!personNameParts.firstName || !personNameParts.lastName) {
      toast('Enter a person name as First Last or Last, First.', 'error');
      return;
    }
    if (!confirm(`Create person "${name}" with unspecified details? You can edit them later.`)) {
      return;
    }
    body = { ...personNameParts, gender: 'unspecified' };
  }

  button.disabled = true;
  try {
    const created = await api(config.path, { method: 'POST', body });
    const checked = new Set(Array.from(
      group.querySelectorAll(`[data-role="list-items"] input[name="${kind}"]:checked`),
      checkbox => Number(checkbox.value)));
    checked.add(created.id);

    state[config.stateKey].push(created);
    sortNamedItems(state[config.stateKey]);
    group.querySelector('[data-role="list-items"]').innerHTML = checkboxRows(kind, state[config.stateKey], Array.from(checked));

    if (kind === 'linkTypeIds') {
      document.querySelectorAll('select[name="linkTypeId"]').forEach(select => {
        if (!Array.from(select.options).some(option => option.value === String(created.id))) {
          select.add(new Option(created.name, String(created.id)));
        }
      });
    }

    input.value = '';
    applyListFilter(group);
    updateCheckboxSummary(group);
    toast(`${config.singular[0].toUpperCase()}${config.singular.slice(1)} created.`, 'success');
  } finally {
    button.disabled = false;
  }
}

function badge(text, className = '') {
  return `<span class="badge ${className}">${esc(text)}</span>`;
}

const UI_ICON_PATHS = {
  '\u{1F464}': 'M12 12c2.21 0 4-1.79 4-4s-1.79-4-4-4-4 1.79-4 4 1.79 4 4 4zm0 2c-2.67 0-8 1.34-8 4v2h16v-2c0-2.66-5.33-4-8-4z',
  '\u{1F4CD}': 'M12 2C8.13 2 5 5.13 5 9c0 5.25 7 13 7 13s7-7.75 7-13c0-3.87-3.13-7-7-7zm0 9.5c-1.38 0-2.5-1.12-2.5-2.5s1.12-2.5 2.5-2.5 2.5 1.12 2.5 2.5-1.12 2.5-2.5 2.5z',
  '\u{1F30D}': 'M12 2C6.48 2 2 6.48 2 12s4.48 10 10 10 10-4.48 10-10S17.52 2 12 2zm-1 17.93c-3.95-.49-7-3.85-7-7.93 0-.62.08-1.21.21-1.79L9 15v1c0 1.1.9 2 2 2v1.93zm6.9-2.54c-.26-.81-1-1.39-1.9-1.39h-1v-3c0-.55-.45-1-1-1H8v-2h2c.55 0 1-.45 1-1V7h2c1.1 0 2-.9 2-2v-.41c2.93 1.19 5 4.06 5 7.41 0 2.08-.8 3.97-2.1 5.39z',
  '\u{1F6C2}': 'M14.4 6L14 4H5v17h2v-7h5.6l.4 2h7V6z',
  '\u{1F6BB}': 'M5.5 22v-7.5H4V9c0-1.1.9-2 2-2h3c1.1 0 2 .9 2 2v5.5H9.5V22h-4zM18 22v-6h3l-2.5-7h-.5V7c0-.55-.45-1-1-1s-1 .45-1 1v2h-.5L13 16h3v6h2z',
  '\u{1F4C5}': 'M19 3h-1V1h-2v2H8V1H6v2H5c-1.11 0-2 .9-2 2v14c0 1.1.89 2 2 2h14c1.1 0 2-.9 2-2V5c0-1.1-.9-2-2-2zm0 16H5V8h14v11z',
  '\u{1F50D}': 'M15.5 14h-.79l-.28-.27C15.41 12.59 16 11.11 16 9.5 16 5.91 13.09 3 9.5 3S3 5.91 3 9.5 5.91 16 9.5 16c1.61 0 3.09-.59 4.23-1.57l.27.28v.79l5 4.99L20.49 19l-4.99-5zm-6 0C7.01 14 5 11.99 5 9.5S7.01 5 9.5 5 14 7.01 14 9.5 11.99 14 9.5 14z',
  '\u{1F50E}': 'M15.5 14h-.79l-.28-.27C15.41 12.59 16 11.11 16 9.5 16 5.91 13.09 3 9.5 3S3 5.91 3 9.5 5.91 16 9.5 16c1.61 0 3.09-.59 4.23-1.57l.27.28v.79l5 4.99L20.49 19l-4.99-5zm-6 0C7.01 14 5 11.99 5 9.5S7.01 5 9.5 5 14 7.01 14 9.5 11.99 14 9.5 14z',
  '\u{1F517}': 'M3.9 12c0-1.71 1.39-3.1 3.1-3.1h4V7H7c-2.76 0-5 2.24-5 5s2.24 5 5 5h4v-1.9H7c-1.71 0-3.1-1.39-3.1-3.1zM8 13h8v-2H8v2zm9-6h-4v1.9h4c1.71 0 3.1 1.39 3.1 3.1s-1.39 3.1-3.1 3.1h-4V17h4c2.76 0 5-2.24 5-5s-2.24-5-5-5z',
  '\u{1F4DA}': 'M4 6H2v14c0 1.1.9 2 2 2h14v-2H4V6zm16-4H8c-1.1 0-2 .9-2 2v12c0 1.1.9 2 2 2h12c1.1 0 2-.9 2-2V4c0-1.1-.9-2-2-2zm-1 9H9V9h10v2zm-4 4H9v-2h6v2zm4-8H9V5h10v2z',
  '\u{1F465}': 'M16 11c1.66 0 2.99-1.34 2.99-3S17.66 5 16 5c-1.66 0-3 1.34-3 3s1.34 3 3 3zm-8 0c1.66 0 2.99-1.34 2.99-3S9.66 5 8 5C6.34 5 5 6.34 5 8s1.34 3 3 3zm0 2c-2.33 0-7 1.17-7 3.5V19h14v-2.5c0-2.33-4.67-3.5-7-3.5zm8 0c-.29 0-.62.02-.97.05 1.16.84 1.97 1.97 1.97 3.45V19h6v-2.5c0-2.33-4.67-3.5-7-3.5z',
  '\u{1F3F7}': 'M17.63 5.84C17.27 5.33 16.67 5 16 5L5 5.01C3.9 5.01 3 5.9 3 7v10c0 1.1.9 1.99 2 1.99L16 19c.67 0 1.27-.33 1.63-.84L22 12l-4.37-6.16z',
  '\u{2699}': 'M19.14 12.94c.04-.3.06-.61.06-.94 0-.32-.02-.64-.07-.94l2.03-1.58c.18-.14.23-.41.12-.61l-1.92-3.32c-.12-.22-.37-.29-.59-.22l-2.39.96c-.5-.38-1.03-.7-1.62-.94l-.36-2.54c-.04-.24-.24-.41-.48-.41h-3.84c-.24 0-.43.17-.47.41l-.36 2.54c-.59.24-1.13.57-1.62.94l-2.39-.96c-.22-.08-.47 0-.59.22L2.74 8.87c-.12.21-.08.47.12.61l2.03 1.58c-.05.3-.09.63-.09.94s.02.64.07.94l-2.03 1.58c-.18.14-.23.41-.12.61l1.92 3.32c.12.22.37.29.59.22l2.39-.96c.5.38 1.03.7 1.62.94l.36 2.54c.05.24.24.41.48.41h3.84c.24 0 .44-.17.47-.41l.36-2.54c.59-.24 1.13-.56 1.62-.94l2.39.96c.22.08.47 0 .59-.22l1.92-3.32c.12-.22.07-.47-.12-.61l-2.01-1.58zM12 15.6c-1.98 0-3.6-1.62-3.6-3.6s1.62-3.6 3.6-3.6 3.6 1.62 3.6 3.6-1.62 3.6-3.6 3.6z',
  '\u{1F524}': 'M2.5 4v3h5v12h3V7h5V4h-13zm19 5h-9v3h3v7h3v-7h3V9z',
  '\u{1F4AC}': 'M20 2H4c-1.1 0-2 .9-2 2v18l4-4h14c1.1 0 2-.9 2-2V4c0-1.1-.9-2-2-2z',
  '\u{1F4CB}': 'M19 2h-4.18C14.4.84 13.3 0 12 0c-1.3 0-2.4.84-2.82 2H5c-1.1 0-2 .9-2 2v16c0 1.1.9 2 2 2h14c1.1 0 2-.9 2-2V4c0-1.1-.9-2-2-2zm-7 0c.55 0 1 .45 1 1s-.45 1-1 1-1-.45-1-1 .45-1 1-1zm7 18H5V4h2v3h10V4h2v16z',
  '\u{1F532}': 'M3 3v8h8V3H3zm6 6H5V5h4v4zm-6 4v8h8v-8H3zm6 6H5v-4h4v4zm4-16v8h8V3h-8zm6 6h-4V5h4v4zm-6 4v8h8v-8h-8zm6 6h-4v-4h4v4z',
  '\u{1F5C2}': 'M19 13H5c-1.1 0-2 .9-2 2v4c0 1.1.9 2 2 2h14c1.1 0 2-.9 2-2v-4c0-1.1-.9-2-2-2zm0-8H5c-1.1 0-2 .9-2 2v4c0 1.1.9 2 2 2h14c1.1 0 2-.9 2-2V7c0-1.1-.9-2-2-2z',
  '\u{23F3}': 'M6 2v6h.01L6 8.01 10 12l-4 4 .01.01H6V22h12v-5.99h-.01L18 16l-4-4 4-3.99-.01-.01H18V2H6z',
  '\u{2705}': 'M12 2C6.48 2 2 6.48 2 12s4.48 10 10 10 10-4.48 10-10S17.52 2 12 2zm-2 15l-5-5 1.41-1.41L10 14.17l7.59-7.59L19 8l-9 9z',
  '\u{270F}': 'M3 17.25V21h3.75L17.81 9.94l-3.75-3.75L3 17.25zM20.71 7.04c.39-.39.39-1.02 0-1.41l-2.34-2.34c-.39-.39-1.02-.39-1.41 0l-1.83 1.83 3.75 3.75 1.83-1.83z',
  '\u{1F5D1}': 'M6 19c0 1.1.9 2 2 2h8c1.1 0 2-.9 2-2V7H6v12zM19 4h-3.5l-1-1h-5l-1 1H5v2h14V4z',
  '\u{1F4E5}': 'M19 3h-4.18C14.4 1.84 13.3 1 12 1c-1.3 0-2.4.84-2.82 2H5c-1.1 0-2 .9-2 2v14c0 1.1.9 2 2 2h14c1.1 0 2-.9 2-2V5c0-1.1-.9-2-2-2zm-7 0c.55 0 1 .45 1 1s-.45 1-1 1-1-.45-1-1 .45-1 1-1zm7 16H5V5h2v3h10V5h2v14zm-6-9h-2v3H8l4 4 4-4h-3v-3z',
  '\u{1F9F9}': 'M19 6.41L17.59 5 12 10.59 6.41 5 5 6.41 10.59 12 5 17.59 6.41 19 12 13.41 17.59 19 19 17.59 13.41 12z',
  '\u{2B05}': 'M20 11H7.83l5.59-5.59L12 4l-8 8 8 8 1.41-1.41L7.83 13H20v-2z',
  '\u{27A1}': 'M12 4l-1.41 1.41L16.17 11H4v2h12.17l-5.58 5.59L12 20l8-8z',
  '\u{2795}': 'M19 13h-6v6h-2v-6H5v-2h6V5h2v6h6v2z',
  '\u{274C}': 'M19 6.41L17.59 5 12 10.59 6.41 5 5 6.41 10.59 12 5 17.59 6.41 19 12 13.41 17.59 19 19 17.59 13.41 12z',
  '\u{267B}': 'M12 6v3l4-4-4-4v3c-4.42 0-8 3.58-8 8 0 1.57.46 3.03 1.24 4.26L6.7 14.8c-.45-.83-.7-1.79-.7-2.8 0-3.31 2.69-6 6-6zm6.76 1.74L17.3 9.2c.44.84.7 1.79.7 2.8 0 3.31-2.69 6-6 6v-3l-4 4 4 4v-3c4.42 0 8-3.58 8-8 0-1.57-.46-3.03-1.24-4.26z',
  '\u{1F680}': 'M9.19 6.35c-2.04 2.29-3.44 5.58-3.57 5.89L2 12.5l2.62-2.62c.21-.75.57-1.61 1.07-2.53l3.5-1zm8.46 8.46l-1 3.5c-.92.5-1.78.86-2.53 1.07L11.5 22l.26-3.62c.31-.13 3.6-1.53 5.89-3.57zM18.5 3.5c-3.92 0-7.61 1.6-10.5 4.5l-2 2c-1.1 1.1-1.77 2.18-1.35 2.6l.9.9c.42.42 1.5-.25 2.6-1.35l2-2c2.9-2.89 4.5-6.58 4.5-10.5V3.5h2zM12 13c-.83 0-1.5-.67-1.5-1.5S11.17 10 12 10s1.5.67 1.5 1.5S12.83 13 12 13z',
  '\u{1F514}': 'M12 22c1.1 0 2-.9 2-2h-4c0 1.1.9 2 2 2zm6-6v-5c0-3.07-1.63-5.64-4.5-6.32V4c0-.83-.67-1.5-1.5-1.5s-1.5.67-1.5 1.5v.68C7.64 5.36 6 7.92 6 11v5l-2 2v1h16v-1l-2-2z',
  '\u{2B06}': 'M4 12l1.41 1.41L11 7.83V20h2V7.83l5.58 5.59L20 12l-8-8-8 8z',
  '\u{2B07}': 'M20 12l-1.41-1.41L13 16.17V4h-2v12.17l-5.58-5.59L4 12l8 8 8-8z',
  '\u{1F504}': 'M17.65 6.35C16.2 4.9 14.21 4 12 4c-4.42 0-7.99 3.58-7.99 8s3.57 8 7.99 8c3.73 0 6.84-2.55 7.73-6h-2.08c-.82 2.33-3.04 4-5.65 4-3.31 0-6-2.69-6-6s2.69-6 6-6c1.66 0 3.14.69 4.22 1.78L13 11h7V4l-2.35 2.35z',
  '\u{1F4BE}': 'M17 3H5c-1.11 0-2 .9-2 2v14c0 1.1.89 2 2 2h14c1.1 0 2-.9 2-2V7l-4-4zm-5 16c-1.66 0-3-1.34-3-3s1.34-3 3-3 3 1.34 3 3-1.34 3-3 3zm3-10H5V5h10v4z',
  '\u{1F4DD}': 'M14 2H6c-1.1 0-2 .9-2 2v16c0 1.1.9 2 2 2h12c1.1 0 2-.9 2-2V8l-6-6zm2 16H8v-2h8v2zm0-4H8v-2h8v2zm-3-5V3.5L18.5 9H13z',
  '\u{1F9FE}': 'M19 3H5c-1.1 0-2 .9-2 2v14c0 1.1.9 2 2 2h14c1.1 0 2-.9 2-2V5c0-1.1-.9-2-2-2zm-2 10H7v-2h10v2zm0-4H7V7h10v2zm0 8H7v-2h10v2z',
  '\u{2601}': 'M19.35 10.04C18.67 6.59 15.64 4 12 4 9.11 4 6.6 5.64 5.35 8.04 2.34 8.36 0 10.91 0 14c0 3.31 2.69 6 6 6h13c2.76 0 5-2.24 5-5 0-2.64-2.05-4.78-4.65-4.96zM14 13v4h-4v-4H7l5-5 5 5h-3z'
};

function uiIcon(glyph) {
  const key = String(glyph).replace(/\uFE0F/g, '');
  const path = UI_ICON_PATHS[key];
  if (!path) {
    return `<span class="ui-icon" aria-hidden="true">${esc(glyph)}</span>`;
  }
  return `<svg class="ui-icon" viewBox="0 0 24 24" aria-hidden="true" focusable="false"><path d="${path}"/></svg>`;
}

function iconButton(action, icon, label, extra = '', className = 'btn small ghost') {
  return `<button type="button" class="${className}" data-action="${action}" ${extra} title="${esc(label)}" aria-label="${esc(label)}">${uiIcon(icon)}</button>`;
}

function submitButton(icon, label, className = 'btn primary') {
  return `<button type="submit" class="${className}" title="${esc(label)}" aria-label="${esc(label)}">${uiIcon(icon)}</button>`;
}

function roleButton(role, icon, label, extra = '', className = 'btn small ghost') {
  return `<button type="button" class="${className}" data-role="${role}" ${extra} title="${esc(label)}" aria-label="${esc(label)}">${uiIcon(icon)}</button>`;
}

function tagBadge(tag, scope = 'links') {
  const params = scope === 'people' ? state.peopleSearch.params : state.search.params;
  const active = paramIds('tagIds', params).includes(tag.id);
  const label = `Filter by tag ${tag.name}`;
  return `<button type="button" class="badge badge-button ${active ? 'active' : ''}" data-action="filter-tag" data-scope="${scope}" data-id="${tag.id}" title="${esc(label)}" aria-label="${esc(label)}">${uiIcon('🏷️')} #${esc(tag.name)}</button>`;
}

function personBadge(person) {
  const active = paramIds('personIds').includes(person.id);
  const label = `Filter by person ${personName(person)}`;
  return `<button type="button" class="badge badge-button ${active ? 'active' : ''}" data-action="filter-person" data-id="${person.id}" title="${esc(label)}" aria-label="${esc(label)}">${uiIcon('👤')} ${esc(personName(person))}</button>`;
}

function linkCard(link) {
  const score = link.score == null ? '' : badge(`score ${link.score.toFixed(2)}`, 'score');
  const listOptions = state.lists.length
    ? state.lists.map(list => `<option value="${list.id}">${esc(list.name)}</option>`).join('')
    : '<option value="">No lists yet</option>';

  const image = link.imagePath
    ? `<img class="link-image" src="${esc(link.imagePath)}" alt="" loading="lazy">`
    : '';

  return `<article class="card">
    <div class="card-head ${image ? 'with-image' : ''}">
      ${image}
      <a href="${esc(link.url)}" target="_blank" rel="noopener noreferrer">${esc(link.title)}</a>
      ${score}
    </div>
    <div class="url">${esc(link.url)}</div>
    ${link.description ? `<p>${esc(link.description)}</p>` : ''}
    <div class="badges">
      ${badge(link.linkTypeName, 'type')}
      ${link.language ? badge(link.language, 'language') : ''}
      ${link.tags.map(tagBadge).join('')}
      ${link.topics.map(topic => badge(topic.name)).join('')}
      ${link.people.map(personBadge).join('')}
    </div>
    <div class="card-actions">
      ${iconButton('edit-link', '✏️', 'Edit link', `data-id="${link.id}"`)}
      ${iconButton('delete-link', '🗑️', 'Delete link', `data-id="${link.id}"`, 'btn small danger')}
      <select data-role="add-to-list" title="Reading list" aria-label="Reading list">${listOptions}</select>
      ${iconButton('add-link-to-list', '📥', 'Add link to list', `data-id="${link.id}"`, 'btn small')}
    </div>
  </article>`;
}

function renderSearch() {
  const result = state.search.result;
  const status = state.search.params.get('readStatus') || 'all';
  const readingListId = state.search.params.get('readingListId') || '';

  viewEl.innerHTML = `
    <div class="view-head"><div><h2>Search links</h2><p>Ranked full-text search with faceted filters.</p></div></div>
    <section class="panel">
      <form id="search-form" class="search-form">
        <div class="field grow"><label for="q">Query</label><input id="q" name="q" type="text" placeholder="Type to search titles and descriptions" value="${esc(state.search.params.get('q') || '')}"></div>
        ${checkboxGroup('tagIds', 'Tags', state.tags, paramIds('tagIds'))}
        ${checkboxGroup('personIds', 'People', state.people, paramIds('personIds'))}
        ${checkboxGroup('linkTypeIds', 'Types', state.types, paramIds('linkTypeIds'))}
        ${checkboxGroup('topicIds', 'Topics', state.topics, paramIds('topicIds'))}
        <div class="field"><label for="readingListId">Reading list</label>
          <select id="readingListId" name="readingListId">
            <option value="">Any list</option>
            ${state.lists.map(list => `<option value="${list.id}" ${String(list.id) === readingListId ? 'selected' : ''}>${esc(list.name)}</option>`).join('')}
          </select>
        </div>
        <div class="field"><label for="readStatus">Status</label>
          <select id="readStatus" name="readStatus">
            <option value="all" ${status === 'all' ? 'selected' : ''}>Any</option>
            <option value="read" ${status === 'read' ? 'selected' : ''}>Read</option>
            <option value="unread" ${status === 'unread' ? 'selected' : ''}>Unread</option>
          </select>
        </div>
        ${submitButton('🔍', 'Search links')}
        ${iconButton('clear-search', '🧹', 'Clear search filters', '', 'btn ghost')}
      </form>
    </section>
    <div>${renderResults(result)}</div>`;
}

function renderResults(result) {
  if (!result) {
    return '<div class="empty">Loading…</div>';
  }
  if (!result.items.length) {
    return '<div class="empty">No links found. Try another query or clear the filters.</div>';
  }

  const from = (result.page - 1) * result.pageSize + 1;
  const to = Math.min(result.page * result.pageSize, result.total);
  return `<div class="results">${result.items.map(linkCard).join('')}</div>
    <div class="pager">
      ${iconButton('page', '⬅️', 'Previous page', `data-page="${result.page - 1}" ${result.page <= 1 ? 'disabled' : ''}`, 'btn small')}
      <span>${from}–${to} of ${result.total}</span>
      ${iconButton('page', '➡️', 'Next page', `data-page="${result.page + 1}" ${to >= result.total ? 'disabled' : ''}`, 'btn small')}
    </div>`;
}

function renderLinks() {
  viewEl.innerHTML = `
    <div class="view-head">
      <div><h2>Links</h2><p>${state.links.length} stored link${state.links.length === 1 ? '' : 's'}.</p></div>
      <div class="head-actions">${iconButton('new-link', '➕', 'New link', '', 'btn primary')}</div>
    </div>
    <div class="results">${state.links.length
      ? state.links.map(linkCard).join('')
      : '<div class="empty">No links yet. Add your first link to get started.</div>'}</div>`;
}

function renderLists() {
  const rows = state.lists.map(list => {
    const percent = list.linkCount ? Math.round(list.readCount / list.linkCount * 100) : 0;
    const label = `Select reading list ${list.name}`;
    return `<button type="button" class="list-row ${list.id === state.selectedListId ? 'active' : ''}" data-action="select-list" data-id="${list.id}" title="${esc(label)}" aria-label="${esc(label)}">
      <span style="min-width:0;flex:1">
        <strong>${uiIcon('📚')} ${esc(list.name)}</strong>
        <small>${list.readCount}/${list.linkCount} read · ${list.unreadCount} unread</small>
        <span class="progress"><span style="width:${percent}%"></span></span>
      </span>
      <span class="badge">${percent}%</span>
    </button>`;
  }).join('');

  viewEl.innerHTML = `
    <div class="view-head">
      <div><h2>Reading lists</h2><p>Track what you plan to read and what you have finished.</p></div>
      <div class="head-actions">${iconButton('new-list', '➕', 'New reading list', '', 'btn primary')}</div>
    </div>
    <div class="split">
      <div class="stack">${rows || '<div class="empty">No reading lists yet.</div>'}</div>
      <div>${state.listDetail ? renderListDetail(state.listDetail) : '<div class="panel empty">Select a reading list to see its items.</div>'}</div>
    </div>`;
}

function renderListDetail(list) {
  const percent = list.linkCount ? Math.round(list.readCount / list.linkCount * 100) : 0;
  const available = state.links.filter(link => !list.items.some(item => item.link.id === link.id));
  const items = list.items.map(item => `
    <div class="item ${item.isRead ? 'is-read' : ''}">
      <input type="checkbox" data-action="toggle-read" data-list-id="${list.id}" data-link-id="${item.link.id}" ${item.isRead ? 'checked' : ''} title="Mark as read" aria-label="Mark ${esc(item.link.title)} as read">
      <div class="item-body">
        <a href="${esc(item.link.url)}" target="_blank" rel="noopener noreferrer">${esc(item.link.title)}</a>
        <div class="badges">
          ${badge(item.link.linkTypeName, 'type')}
          ${badge(item.isRead ? 'Read' : 'Unread', item.isRead ? 'read' : 'unread')}
          ${badge(`#${item.sortOrder}`)}
        </div>
      </div>
      ${iconButton('remove-item', '🗑️', 'Remove link from list', `data-list-id="${list.id}" data-link-id="${item.link.id}"`, 'btn small danger')}
    </div>`).join('');

  return `<section class="panel">
    <div class="view-head">
      <div><h3>${esc(list.name)}</h3><p>${esc(list.description || 'No description')} · ${list.readCount}/${list.linkCount} read</p></div>
      <div class="head-actions">
        ${iconButton('mark-all', '✅', 'Mark all as read', `data-id="${list.id}"`, 'btn small')}
        ${iconButton('reset-list', '♻️', 'Reset reading progress', `data-id="${list.id}"`, 'btn small')}
        ${iconButton('edit-list', '✏️', 'Edit reading list', `data-id="${list.id}"`, 'btn small')}
        ${iconButton('delete-list', '🗑️', 'Delete reading list', `data-id="${list.id}"`, 'btn small danger')}
      </div>
    </div>
    <div class="progress"><span style="width:${percent}%"></span></div>
    <div class="inline-form" style="margin-top:16px">
      <select id="add-link-select" title="Link to add" aria-label="Link to add">
        ${available.length
          ? available.map(link => `<option value="${link.id}">${esc(link.title)}</option>`).join('')
          : '<option value="">No available links</option>'}
      </select>
      ${iconButton('add-link-to-selected-list', '➕', 'Add link to list', `data-id="${list.id}" ${available.length ? '' : 'disabled'}`, 'btn')}
    </div>
    <div style="margin-top:12px">${items || '<div class="empty">This list has no links yet.</div>'}</div>
  </section>`;
}

function personActions(person) {
  return `${iconButton('edit-person', '✏️', 'Edit person', `data-id="${person.id}"`)}
    ${iconButton('delete-person', '🗑️', 'Delete person', `data-id="${person.id}"`, 'btn small danger')}`;
}

function checkedIds(form, name) {
  return Array.from(form.querySelectorAll(`input[name="${name}"]:checked`)).map(input => input.value);
}

function attributeOptionsFor(profession) {
  const schema = state.professionSchemas[String(profession || '').trim()];
  return Array.isArray(schema) ? schema : schema?.required || [];
}

function readAttributeFilters(form, includeEmpty = false) {
  const items = state.attributeFilters.map((_, index) => {
    const field = name => String(form.elements[`filter-${name}-${index}`]?.value || '').trim();
    const min = numberOrNull(field('min'));
    const max = numberOrNull(field('max'));
    return {
      profession: field('profession'),
      attribute: field('attribute'),
      value: field('value'),
      min: Number.isFinite(min) ? min : null,
      max: Number.isFinite(max) ? max : null
    };
  });
  return includeEmpty
    ? items
    : items.filter(item => item.profession || item.attribute || item.value || item.min !== null || item.max !== null);
}

function syncAttributeFilters(form) {
  state.attributeFilters = readAttributeFilters(form, true);
}

function renderAttributeFilters() {
  return state.attributeFilters.map((filter, index) => `
    <div class="attribute-filter" data-index="${index}">
      <div class="field"><label>Profession</label>
        <input name="filter-profession-${index}" list="profession-options" data-role="attribute-profession" value="${esc(filter.profession)}" placeholder="e.g. driver" title="Profession" aria-label="Profession">
      </div>
      <div class="field"><label>Attribute name</label>
        <input name="filter-attribute-${index}" list="attribute-options-${index}" value="${esc(filter.attribute)}" placeholder="e.g. driving_license" title="Attribute name" aria-label="Attribute name">
        <datalist id="attribute-options-${index}">
          ${attributeOptionsFor(filter.profession).map(attribute => `<option value="${esc(attribute)}"></option>`).join('')}
        </datalist>
      </div>
      <div class="field"><label>Attribute value</label>
        <input name="filter-value-${index}" value="${esc(filter.value)}" placeholder="e.g. A2" title="Attribute value" aria-label="Attribute value">
      </div>
      <div class="field"><label>Min</label>
        <input name="filter-min-${index}" type="number" step="any" value="${esc(filter.min)}" placeholder="170" title="Minimum value" aria-label="Minimum value">
      </div>
      <div class="field"><label>Max</label>
        <input name="filter-max-${index}" type="number" step="any" value="${esc(filter.max)}" placeholder="175" title="Maximum value" aria-label="Maximum value">
      </div>
      ${iconButton('remove-attribute-filter', '🗑️', 'Remove attribute filter', `data-index="${index}"`)}
    </div>`).join('') || '<p class="hint">No attribute filters yet. Add one to filter by profession attributes.</p>';
}

function readPeopleForm(form) {
  const params = new URLSearchParams();
  const query = form.elements.q?.value.trim();
  if (query) {
    params.set('q', query);
  }
  const tagIds = checkedIds(form, 'tagIds');
  if (tagIds.length) {
    params.set('tagIds', tagIds.join(','));
  }
  for (const name of state.peopleFilterFields) {
    const value = form.elements[name]?.value.trim();
    if (value) {
      params.set(name, value);
    }
  }
  const filters = readAttributeFilters(form);
  if (filters.length) {
    params.set('filters', JSON.stringify(filters));
  }
  params.set('page', '1');
  params.set('pageSize', '20');
  syncAttributeFilters(form);
  return params;
}

function renderPeopleFilterFields(params) {
  return state.peopleFilterFields.map(key => {
    const config = PEOPLE_FILTERS.find(filter => filter[0] === key);
    if (!config) {
      return '';
    }
    const [, label, type, placeholder, icon] = config;
    const step = type === 'number' ? ' step="any"' : '';
    const removeLabel = `Remove ${label} filter`;
    return `<div class="field dynamic-filter" data-filter="${key}">
      <label>${icon} ${esc(label)}</label>
      <span class="dynamic-filter-controls">
        <input name="${key}" type="${type}"${step} placeholder="${esc(placeholder)}" value="${esc(params.get(key) || '')}" title="${esc(label)}" aria-label="${esc(label)}">
        ${iconButton('remove-people-filter', '🗑️', removeLabel, `data-filter="${key}"`)}
      </span>
    </div>`;
  }).join('');
}

function renderPeople() {
  if (state.selectedPersonId && state.personDetail) {
    renderPersonDetail(state.personDetail);
    return;
  }

  const result = state.peopleSearch.result;
  const params = state.peopleSearch.params;
  const value = name => esc(params.get(name) || '');

  viewEl.innerHTML = `
    <div class="view-head">
      <div><h2>People</h2><p>${result ? result.total : 0} people · search by name, profession attributes and tags.</p></div>
      <div class="head-actions">
        <div class="segmented" role="group" aria-label="Display mode">
          ${PEOPLE_MODES.map(([id, icon, label]) => `<button type="button" data-action="people-mode" data-mode="${id}" class="${state.peopleMode === id ? 'active' : ''}" title="${esc(label)}" aria-label="${esc(label)}">${uiIcon(icon)}</button>`).join('')}
        </div>
        ${iconButton('new-person', '➕', 'New person', '', 'btn primary')}
      </div>
    </div>
    <section class="panel">
      <form id="people-search-form" class="search-form people-search-form">
        <div class="field grow"><label for="people-q">Query</label><input id="people-q" name="q" type="text" placeholder="Name, place, gender or bio" value="${value('q')}"></div>
        ${checkboxGroup('tagIds', 'Tags', state.tags, paramIds('tagIds', params))}
        <div class="attribute-filters" data-role="attribute-filters">
          <div class="field-head">
            <label>Attribute filters</label>
            ${iconButton('add-attribute-filter', '➕', 'Add attribute filter', '', 'btn small')}
          </div>
          <datalist id="profession-options">
            ${Object.keys(state.professionSchemas).map(profession => `<option value="${esc(profession)}"></option>`).join('')}
          </datalist>
          ${renderAttributeFilters()}
        </div>
        <div id="people-extra-filters" class="dynamic-filters">${renderPeopleFilterFields(params)}</div>
        <div class="filter-add">
          ${iconButton('toggle-people-filter-menu', '➕', 'Add filter field', 'aria-expanded="false"', 'btn')}
          <div class="filter-menu" data-role="people-filter-menu" hidden>
            ${PEOPLE_FILTERS
              .filter(([key]) => !state.peopleFilterFields.includes(key))
              .map(([key, label, , , icon]) => `<button type="button" data-action="add-people-filter" data-filter="${key}" title="Add ${esc(label)} filter" aria-label="Add ${esc(label)} filter">${uiIcon(icon)} ${esc(label)}</button>`)
              .join('') || '<span class="filter-menu-empty">All filters added</span>'}
          </div>
        </div>
        ${submitButton('🔍', 'Search people')}
        ${iconButton('clear-people-search', '🧹', 'Clear people filters', '', 'btn ghost')}
      </form>
    </section>
    <div>${renderPeopleResults(result)}</div>`;
}

function renderPeopleResults(result) {
  if (!result) {
    return '<div class="empty">Loading…</div>';
  }
  if (!result.items.length) {
    return '<div class="empty">No people found. Try another query or clear the filters.</div>';
  }

  const from = (result.page - 1) * result.pageSize + 1;
  const to = Math.min(result.page * result.pageSize, result.total);
  const container = state.peopleMode === 'list' ? 'people-list' : `people-grid ${state.peopleMode}`;
  return `<div class="${container}">${result.items.map(renderPersonCard).join('')}</div>
    <div class="pager">
      ${iconButton('people-page', '⬅️', 'Previous page', `data-page="${result.page - 1}" ${result.page <= 1 ? 'disabled' : ''}`, 'btn small')}
      <span>${from}–${to} of ${result.total}</span>
      ${iconButton('people-page', '➡️', 'Next page', `data-page="${result.page + 1}" ${to >= result.total ? 'disabled' : ''}`, 'btn small')}
    </div>`;
}

function professionNames(person) {
  return Object.keys(person.professions || {}).map(name => name.charAt(0).toUpperCase() + name.slice(1));
}

function renderPersonCard(person) {
  const id = person.id;
  const name = personName(person);
  const links = personLinksFor(id);
  const expanded = state.expandedPersonIds.has(id);
  const professions = professionNames(person);
  const age = personAge(person);
  const meta = [
    professions.length
      ? professions.map(profession => badge(capitalize(profession), 'profession')).join('')
      : badge('No profession'),
    badge(person.gender || 'unspecified', 'gender'),
    age === null ? '' : badge(`${age} y.o.`, 'age'),
    badge(`${links.length} link${links.length === 1 ? '' : 's'}`, 'links')
  ].join('');
  const linkItems = links.length
    ? `<ul class="person-link-list">${links.map(link => `<li>
        <a href="${esc(link.url)}" target="_blank" rel="noopener noreferrer">${esc(link.title)}</a>
        <small>${esc(link.linkTypeName)} · ${esc(link.url)}</small>
      </li>`).join('')}</ul>`
    : '<p class="hint">No links attached to this person.</p>';
  const listMode = state.peopleMode === 'list';
  const linksToggle = iconButton('toggle-person-links', '🔗', `${expanded ? 'Hide' : 'Show'} links (${links.length})`, `data-id="${id}" aria-expanded="${expanded}"`, 'btn small person-links-toggle');
  const actions = `<div class="card-actions">${personActions(person)}</div>`;

  return `<article class="card person">
    <div class="person-card-head">
      ${personAvatarButton(person)}
      <div class="person-card-body">
        <button type="button" class="link-button person-card-name" data-action="open-person" data-id="${id}" title="Open ${esc(name)}" aria-label="Open ${esc(name)}">${esc(name)}</button>
        <div class="badges person-meta">${meta}</div>
      </div>
      ${listMode ? `${linksToggle}${actions}` : ''}
    </div>
    <div class="badges">${person.tags.map(tag => tagBadge(tag, 'people')).join('')}</div>
    ${listMode ? '' : linksToggle}
    <div class="person-links-panel" id="person-links-${id}" ${expanded ? '' : 'hidden'}>${linkItems}</div>
    ${listMode ? '' : actions}
  </article>`;
}

function renderPersonDetail(detail) {
  const person = detail.person;
  const name = personName(person);
  const professions = Object.entries(person.professions || {}).map(([profession, attributes]) => {
    const details = Object.entries(attributes)
      .map(([key, value]) => `${esc(key)}: ${esc(value)}`)
      .join(', ');
    return `<div class="fact"><small>${esc(profession)}</small><strong>${details || '—'}</strong></div>`;
  }).join('');
  const facts = [
    ['Born', formatDate(person.birthDate)],
    ['Died', formatDate(person.deathDate)],
    ['Birth place', person.birthPlace || '—'],
    ['Nationality', person.nationality || '—'],
    ['Citizenship', person.citizenship || '—'],
    ['Gender', person.gender || '—']
  ].map(([label, fact]) => `<div class="fact"><small>${label}</small><strong>${esc(fact)}</strong></div>`).join('') + professions;

  viewEl.innerHTML = `
    <div class="view-head">
      <div><h2>${esc(name)}</h2><p>Person profile and all related links.</p></div>
      <div class="head-actions">${iconButton('back-people', '⬅️', 'Back to people', '', 'btn')}</div>
    </div>
    <section class="panel person-detail">
      <div class="person-detail-head">
        ${personAvatar(person, 'avatar large')}
        <div>
          <h3>${esc(name)}</h3>
          <p>${esc(person.bio || 'No bio')}</p>
          <div class="badges">${person.tags.map(tag => tagBadge(tag, 'people')).join('')}</div>
        </div>
      </div>
      <div class="fact-grid">${facts}</div>
      <div class="card-actions">
        ${personActions(person)}
        ${iconButton('filter-person', '🔍', 'Show person links in search', `data-id="${person.id}"`, 'btn small')}
      </div>
    </section>
    <div class="view-head"><div><h3>Links (${detail.links.length})</h3><p>Everything connected to this person.</p></div></div>
    <div class="results">${detail.links.length
      ? detail.links.map(linkCard).join('')
      : '<div class="empty">No links are attached to this person yet.</div>'}</div>`;
}

function applyTaxonomyFilter(panel) {
  const input = panel.querySelector('[data-role="taxonomy-filter"]');
  const empty = panel.querySelector('[data-role="taxonomy-empty"]');
  const query = normalizeListItemName(input.value);
  let visible = 0;

  panel.querySelectorAll('[data-role="taxonomy-item"]').forEach(item => {
    const matches = !query || normalizeListItemName(item.dataset.name).includes(query);
    item.hidden = !matches;
    if (matches) {
      visible++;
    }
  });
  empty.hidden = visible > 0 || !query;
  empty.textContent = `No matches for "${input.value.trim()}". Add it above.`;
}

function renderTaxonomy() {
  const sections = Object.entries(TAXONOMY).map(([kind, config]) => {
    const items = state[kind].map(item => `
      <li data-role="taxonomy-item" data-name="${esc(item.name)}">
        <span>${kind === 'tags' ? tagBadge(item) : esc(item.name)}</span>
        <span>
          ${iconButton('edit-taxonomy', '✏️', `Edit ${config.singular}`, `data-kind="${kind}" data-id="${item.id}" data-name="${esc(item.name)}"`)}
          ${iconButton('delete-taxonomy', '🗑️', `Delete ${config.singular}`, `data-kind="${kind}" data-id="${item.id}"`, 'btn small danger')}
        </span>
      </li>`).join('');
    return `<section class="panel" data-role="taxonomy-panel">
      <h3>${esc(config.label)}</h3>
      <form class="inline-form" data-taxonomy="${kind}">
        <input name="name" type="text" placeholder="New ${esc(config.singular)}" title="New ${esc(config.singular)}" aria-label="New ${esc(config.singular)}" required maxlength="150">
        ${submitButton('➕', `Add ${config.singular}`)}
      </form>
      <div class="taxonomy-filter-row">
        <input type="search" data-role="taxonomy-filter" placeholder="Filter ${esc(config.label.toLowerCase())}" title="Filter ${esc(config.label)}" aria-label="Filter ${esc(config.label)}" autocomplete="off" spellcheck="false">
      </div>
      <ul class="taxonomy-list">
        ${items || '<li data-role="taxonomy-none">No entries yet.</li>'}
        <li class="list-filter-empty" data-role="taxonomy-empty" hidden></li>
      </ul>
    </section>`;
  }).join('');

  viewEl.innerHTML = `
    <div class="view-head"><div><h2>Taxonomy</h2><p>Manage link types, tags and topics.</p></div></div>
    <div class="taxonomy-grid">${sections}</div>`;
}

function showModal(title, body, onSubmit, submitLabel = 'Save', submitIcon = '💾') {
  clipboardImageHandler = null;
  modalRoot.innerHTML = `<div class="modal-backdrop">
    <form class="modal" id="modal-form">
      <h3>${esc(title)}</h3>
      ${body}
      <footer>
        ${iconButton('close-modal', '❌', 'Cancel', '', 'btn')}
        ${submitButton(submitIcon, submitLabel)}
      </footer>
    </form>
  </div>`;

  const form = document.getElementById('modal-form');
  form.addEventListener('submit', async event => {
    event.preventDefault();
    const submit = form.querySelector('[type="submit"]');
    submit.disabled = true;
    try {
      await onSubmit(new FormData(form));
      closeModal();
    } catch (error) {
      toast(error.message, 'error');
      submit.disabled = false;
    }
  });
  form.querySelector('input, textarea, select')?.focus();
}

function closeModal() {
  clipboardImageHandler = null;
  if (imagePreviewUrl) {
    URL.revokeObjectURL(imagePreviewUrl);
    imagePreviewUrl = null;
  }
  modalRoot.innerHTML = '';
}

function linkModal(link) {
  const editing = Boolean(link);
  const originalImageUrl = link?.imagePath && /^https?:\/\//i.test(link.imagePath) ? link.imagePath : '';
  let pastedImage = null;

  showModal(editing ? 'Edit link' : 'New link', `
    <div class="field"><label>URL</label><input name="url" type="url" required maxlength="2048" value="${esc(link?.url || 'https://')}"></div>
    <div class="field"><label>Title</label><input name="title" type="text" required maxlength="300" value="${esc(link?.title || '')}"></div>
    <div class="field"><label>Description</label><textarea name="description" maxlength="4000">${esc(link?.description || '')}</textarea></div>
    <div class="field"><label>Language (optional)</label><input name="language" type="text" maxlength="50" placeholder="en" value="${esc(link?.language || '')}"></div>
    <div class="field image-editor">
      <label>Image</label>
      ${link?.imagePath ? `<img class="image-preview-current" src="${esc(link.imagePath)}" alt="Current link image">` : ''}
      <div class="paste-zone" data-role="image-paste-zone" tabindex="0" role="button" title="Paste image from clipboard" aria-label="Paste image from clipboard">${uiIcon('📋')} Click here and press Ctrl+V to paste an image</div>
      <img data-role="image-preview" class="image-preview" alt="Image preview" hidden>
      <input name="image" type="file" accept="image/*" title="Image file" aria-label="Image file">
      <input name="imageUrl" type="url" maxlength="300" placeholder="https://example.com/cover.png" title="Image URL" aria-label="Image URL" value="${esc(originalImageUrl)}">
      ${link?.imagePath ? `<label class="checkbox-row"><input type="checkbox" name="clearImage"> ${uiIcon('🗑️')} Remove current image</label>` : ''}
      <p class="hint">Use one source: file, URL, clipboard paste or remove.</p>
    </div>
    <p class="hint" id="hashtag-hint"></p>
    <div class="field"><label>Link type</label><select name="linkTypeId" required>
      ${state.types.map(type => `<option value="${type.id}" ${link?.linkTypeId === type.id ? 'selected' : ''}>${esc(type.name)}</option>`).join('')}
    </select></div>
    ${checkboxGroup('tagIds', 'Tags', state.tags, link?.tags.map(tag => tag.id) || [])}
    ${checkboxGroup('personIds', 'People', state.people, link?.people.map(person => person.id) || [])}
    ${checkboxGroup('topicIds', 'Topics', state.topics, link?.topics.map(topic => topic.id) || [])}
  `, async form => {
    const image = form.get('image');
    const imageUrl = String(form.get('imageUrl') || '').trim();
    const clearImage = Boolean(form.get('clearImage'));
    const requestedImageUrl = clearImage && imageUrl === originalImageUrl ? '' : imageUrl;
    const sources = [image?.size > 0, Boolean(requestedImageUrl), Boolean(pastedImage), clearImage].filter(Boolean).length;
    if (sources > 1) {
      throw new Error('Choose only one image action: file, URL, clipboard or remove.');
    }
    if (requestedImageUrl && !/^https?:\/\//i.test(requestedImageUrl)) {
      throw new Error('Image URL must start with http:// or https://.');
    }

    const payload = {
      url: form.get('url').trim(),
      title: form.get('title').trim(),
      description: form.get('description').trim(),
      language: form.get('language').trim(),
      linkTypeId: Number(form.get('linkTypeId')),
      tagIds: form.getAll('tagIds').map(Number),
      personIds: form.getAll('personIds').map(Number),
      topicIds: form.getAll('topicIds').map(Number)
    };
    const saved = await api(editing ? `/api/links/${link.id}` : '/api/links', {
      method: editing ? 'PUT' : 'POST',
      body: payload
    });

    if (clearImage) {
      await api(`/api/links/${saved.id}/image`, { method: 'DELETE' });
    } else if (pastedImage) {
      const upload = new FormData();
      upload.append('image', pastedImage, pastedImage.name || 'clipboard.png');
      await api(`/api/links/${saved.id}/image`, { method: 'POST', form: upload });
    } else if (image?.size > 0) {
      const upload = new FormData();
      upload.append('image', image);
      await api(`/api/links/${saved.id}/image`, { method: 'POST', form: upload });
    } else if (requestedImageUrl) {
      await api(`/api/links/${saved.id}/image-url`, { method: 'POST', body: { url: requestedImageUrl } });
    }

    await refresh();
    toast(editing ? 'Link updated.' : 'Link created.', 'success');
  }, editing ? 'Save changes' : 'Create link', editing ? '💾' : '➕');

  const form = document.getElementById('modal-form');
  const hint = document.getElementById('hashtag-hint');
  const updateHint = () => {
    const tags = extractHashtags(`${form.elements.title.value} ${form.elements.description.value}`);
    hint.textContent = tags.length
      ? `Detected tags: ${tags.map(tag => `#${tag}`).join(' ')}`
      : 'Use #tag in the title or description to add tags automatically.';
  };
  form.elements.title.addEventListener('input', updateHint);
  form.elements.description.addEventListener('input', updateHint);
  updateHint();

  const zone = form.querySelector('[data-role="image-paste-zone"]');
  const preview = form.querySelector('[data-role="image-preview"]');
  zone.addEventListener('click', () => zone.focus());

  clipboardImageHandler = event => {
    const image = Array.from(event.clipboardData?.files || [])
      .find(item => item.type.startsWith('image/'));
    if (!image) {
      return;
    }
    event.preventDefault();
    pastedImage = image;
    if (imagePreviewUrl) {
      URL.revokeObjectURL(imagePreviewUrl);
    }
    imagePreviewUrl = URL.createObjectURL(image);
    preview.src = imagePreviewUrl;
    preview.hidden = false;
    zone.innerHTML = `${uiIcon('📋')} ${esc(`Pasted image: ${image.name || 'clipboard.png'}`)}`;
  };
}

function personModal(person) {
  const editing = Boolean(person);
  const value = name => esc(person?.[name] ?? '');
  const originalPhotoUrl = person?.photoPath && /^https?:\/\//i.test(person.photoPath) ? person.photoPath : '';
  const professionsDraft = JSON.parse(JSON.stringify(person?.professions || {}));
  let mode = 'form';
  let pastedImage = null;

  const requiredFor = profession => {
    const schema = state.professionSchemas[profession];
    return Array.isArray(schema) ? schema : schema?.required || [];
  };
  const allProfessionNames = () => Array.from(new Set([
    ...Object.keys(state.professionSchemas),
    ...Object.keys(professionsDraft)
  ]));

  showModal(editing ? 'Edit person' : 'New person', `
    <div class="form-grid">
      <div class="field"><label>Last name</label><input name="lastName" type="text" required maxlength="100" value="${value('lastName')}"></div>
      <div class="field"><label>First name</label><input name="firstName" type="text" required maxlength="100" value="${value('firstName')}"></div>
      <div class="field"><label>Middle name</label><input name="middleName" type="text" maxlength="100" value="${value('middleName')}"></div>
      <div class="field"><label>Birth date</label><input name="birthDate" type="date" value="${value('birthDate')}"></div>
      <div class="field"><label>Death date</label><input name="deathDate" type="date" value="${value('deathDate')}"></div>
      <div class="field"><label>Birth place</label><input name="birthPlace" type="text" maxlength="200" value="${value('birthPlace')}"></div>
      <div class="field"><label>Nationality</label><input name="nationality" type="text" maxlength="100" value="${value('nationality')}"></div>
      <div class="field"><label>Citizenship</label><input name="citizenship" type="text" maxlength="100" value="${value('citizenship')}"></div>
      <div class="field"><label>Gender (required)</label><input name="gender" type="text" list="gender-options" required maxlength="50" value="${value('gender') || 'unspecified'}">
        <datalist id="gender-options"><option value="female"></option><option value="male"></option><option value="other"></option><option value="unspecified"></option></datalist>
      </div>
    </div>
    <div class="field"><label>Bio</label><textarea name="bio" maxlength="2000">${esc(person?.bio || '')}</textarea></div>
    <div class="field">
      <div class="field-head">
        <label>Professions</label>
        <div class="segmented" data-role="profession-mode" role="group" aria-label="Profession input mode">
          <button type="button" data-mode="form" class="active" title="Form mode" aria-label="Form mode">${uiIcon('📝')}</button>
          <button type="button" data-mode="json" title="Raw JSON mode" aria-label="Raw JSON mode">${uiIcon('🧾')}</button>
        </div>
      </div>
      <div data-role="profession-form" class="profession-form">
        <div class="inline-form">
          <select data-role="profession-select" aria-label="Add profession">
            <option value="">Choose a profession…</option>
            ${allProfessionNames().map(name => `<option value="${esc(name)}">${esc(capitalize(name))}</option>`).join('')}
          </select>
          ${roleButton('add-profession', '➕', 'Add profession', '', 'btn small')}
        </div>
        <div data-role="profession-fields" class="profession-fields"></div>
      </div>
      <div data-role="profession-json" hidden>
        <textarea name="professions" data-role="professions-json" rows="6">${esc(JSON.stringify(professionsDraft, null, 2))}</textarea>
        <p class="hint">Example: {"athlete":{"height":"180","weight":"75","sport":"running"}}</p>
      </div>
    </div>
    <div class="field avatar-editor">
      <label>Avatar</label>
      ${person?.photoPath ? `<img class="avatar-preview-current" src="${esc(person.photoPath)}" alt="Current avatar">` : ''}
      <div class="paste-zone" data-role="avatar-paste-zone" tabindex="0" role="button" title="Paste avatar from clipboard" aria-label="Paste avatar from clipboard">${uiIcon('📋')} Click here and press Ctrl+V to paste an avatar</div>
      <img data-role="avatar-preview" class="avatar-preview" alt="Avatar preview" hidden>
      <input name="photo" type="file" accept="image/*" title="Avatar file" aria-label="Avatar file">
      <input name="photoUrl" type="url" maxlength="300" placeholder="https://example.com/avatar.png" title="Avatar URL" aria-label="Avatar URL" value="${esc(originalPhotoUrl)}">
      ${person?.photoPath ? `<label class="checkbox-row"><input type="checkbox" name="clearPhoto"> ${uiIcon('🗑️')} Remove current avatar</label>` : ''}
      <p class="hint">Use one source: file, URL or clipboard paste.</p>
    </div>
    ${checkboxGroup('tagIds', 'Tags', state.tags, person?.tags.map(tag => tag.id) || [])}
  `, async form => {
    let professions;
    if (mode === 'json') {
      try {
        professions = JSON.parse(String(form.get('professions') || '{}'));
      } catch {
        throw new Error('Professions must be a valid JSON object.');
      }
      if (!professions || typeof professions !== 'object' || Array.isArray(professions)) {
        throw new Error('Professions must be a JSON object.');
      }
    } else {
      syncProfessionDraft();
      professions = professionsDraft;
    }
    for (const [profession, attributes] of Object.entries(professions)) {
      for (const key of requiredFor(profession)) {
        if (!String(attributes[key] ?? '').trim()) {
          throw new Error(`${capitalize(profession)} requires ${key}.`);
        }
      }
    }
    const payload = {
      lastName: form.get('lastName').trim(),
      firstName: form.get('firstName').trim(),
      middleName: form.get('middleName').trim(),
      birthDate: dateOrNull(form.get('birthDate')),
      deathDate: dateOrNull(form.get('deathDate')),
      birthPlace: form.get('birthPlace').trim(),
      nationality: form.get('nationality').trim(),
      citizenship: form.get('citizenship').trim(),
      gender: form.get('gender').trim(),
      bio: form.get('bio').trim(),
      professions,
      tagIds: form.getAll('tagIds').map(Number)
    };
    const saved = await api(editing ? `/api/people/${person.id}` : '/api/people', {
      method: editing ? 'PUT' : 'POST',
      body: payload
    });

    const clearAvatar = Boolean(form.get('clearPhoto'));
    const photo = form.get('photo');
    const url = String(form.get('photoUrl') || '').trim();
    const requestedPhotoUrl = clearAvatar && url === originalPhotoUrl ? '' : url;
    const sources = [photo?.size > 0, Boolean(requestedPhotoUrl), Boolean(pastedImage), clearAvatar].filter(Boolean).length;
    if (sources > 1) {
      throw new Error('Choose only one avatar action: file, URL, clipboard or remove.');
    }
    if (clearAvatar) {
      await api(`/api/people/${saved.id}/photo`, { method: 'DELETE' });
    } else if (pastedImage) {
      const upload = new FormData();
      upload.append('photo', pastedImage, pastedImage.name || 'clipboard.png');
      await api(`/api/people/${saved.id}/photo`, { method: 'POST', form: upload });
    } else if (photo?.size > 0) {
      const upload = new FormData();
      upload.append('photo', photo);
      await api(`/api/people/${saved.id}/photo`, { method: 'POST', form: upload });
    } else if (requestedPhotoUrl) {
      await api(`/api/people/${saved.id}/photo-url`, { method: 'POST', body: { url: requestedPhotoUrl } });
    }

    await refresh();
    toast(editing ? 'Person updated.' : 'Person created.', 'success');
  }, editing ? 'Save changes' : 'Create person', editing ? '💾' : '➕');

  const modal = document.getElementById('modal-form');
  const professionForm = modal.querySelector('[data-role="profession-form"]');
  const professionJson = modal.querySelector('[data-role="profession-json"]');
  const jsonArea = modal.querySelector('[data-role="professions-json"]');
  const professionFields = modal.querySelector('[data-role="profession-fields"]');
  const professionSelect = modal.querySelector('[data-role="profession-select"]');

  function syncProfessionDraft() {
    for (const block of professionFields.querySelectorAll('.profession-block')) {
      const attributes = {};
      for (const input of block.querySelectorAll('input[data-attr]')) {
        attributes[input.dataset.attr] = input.value;
      }
      professionsDraft[block.dataset.profession] = attributes;
    }
  }

  function updateProfessionOptions() {
    for (const option of professionSelect.options) {
      if (option.value) {
        option.disabled = Boolean(professionsDraft[option.value]);
      }
    }
  }

  function renderProfessionFields() {
    professionFields.innerHTML = Object.entries(professionsDraft).map(([profession, attributes]) => {
      const required = requiredFor(profession);
      const custom = Object.keys(attributes).filter(key => !required.includes(key));
      return `<div class="profession-block" data-profession="${esc(profession)}">
        <div class="profession-block-head">
          <strong>${esc(capitalize(profession))}</strong>
          ${roleButton('remove-profession', '🗑️', `Remove ${capitalize(profession)}`, `data-profession="${esc(profession)}"`)}
        </div>
        <div class="profession-attrs">
          ${required.map(key => `<div class="field"><small>${esc(key)} (required)</small><input type="text" data-attr="${esc(key)}" title="${esc(key)} (required)" aria-label="${esc(key)} (required)" value="${esc(attributes[key] || '')}"></div>`).join('')}
          ${custom.map(key => `<div class="field"><small>${esc(key)}</small><span class="dynamic-filter-controls"><input type="text" data-attr="${esc(key)}" title="${esc(key)}" aria-label="${esc(key)}" value="${esc(attributes[key] || '')}">${roleButton('remove-profession-field', '🗑️', `Remove ${key}`, `data-profession="${esc(profession)}" data-attr="${esc(key)}"`)}</span></div>`).join('')}
        </div>
        ${roleButton('add-profession-field', '➕', `Add attribute to ${capitalize(profession)}`, `data-profession="${esc(profession)}"`, 'btn small')}
      </div>`;
    }).join('') || '<p class="hint">No professions added yet.</p>';
    updateProfessionOptions();
  }

  modal.querySelectorAll('[data-role="profession-mode"] button').forEach(button => {
    button.addEventListener('click', () => {
      const nextMode = button.dataset.mode;
      if (nextMode === mode) {
        return;
      }
      if (nextMode === 'json') {
        syncProfessionDraft();
        jsonArea.value = JSON.stringify(professionsDraft, null, 2);
      } else {
        try {
          const parsed = JSON.parse(jsonArea.value || '{}');
          if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) {
            throw new Error('not an object');
          }
          for (const key of Object.keys(professionsDraft)) {
            delete professionsDraft[key];
          }
          Object.assign(professionsDraft, parsed);
        } catch {
          toast('Professions must be a valid JSON object.', 'error');
          return;
        }
        renderProfessionFields();
      }
      mode = nextMode;
      professionForm.hidden = mode !== 'form';
      professionJson.hidden = mode !== 'json';
      modal.querySelectorAll('[data-role="profession-mode"] button').forEach(item =>
        item.classList.toggle('active', item.dataset.mode === mode));
    });
  });

  modal.querySelector('[data-role="add-profession"]').addEventListener('click', () => {
    const profession = professionSelect.value;
    if (!profession) {
      return;
    }
    syncProfessionDraft();
    professionsDraft[profession] = {};
    for (const key of requiredFor(profession)) {
      professionsDraft[profession][key] = '';
    }
    renderProfessionFields();
  });

  professionFields.addEventListener('click', event => {
    const button = event.target.closest('[data-role]');
    if (!button) {
      return;
    }
    const profession = button.dataset.profession;
    switch (button.dataset.role) {
      case 'remove-profession':
        syncProfessionDraft();
        delete professionsDraft[profession];
        renderProfessionFields();
        break;
      case 'remove-profession-field':
        syncProfessionDraft();
        delete professionsDraft[profession][button.dataset.attr];
        renderProfessionFields();
        break;
      case 'add-profession-field':
        syncProfessionDraft();
        button.outerHTML = `<div class="inline-form"><input type="text" data-role="new-attr-name" placeholder="Attribute name" title="Attribute name" aria-label="Attribute name">${roleButton('confirm-add-field', '➕', 'Add attribute', `data-profession="${esc(profession)}"`, 'btn small primary')}${roleButton('cancel-add-field', '❌', 'Cancel', '', 'btn small ghost')}</div>`;
        break;
      case 'confirm-add-field': {
        syncProfessionDraft();
        const name = button.parentElement.querySelector('[data-role="new-attr-name"]').value.trim();
        if (!name) {
          return;
        }
        if (professionsDraft[profession][name] !== undefined) {
          toast('This attribute already exists.', 'error');
          return;
        }
        professionsDraft[profession][name] = '';
        renderProfessionFields();
        break;
      }
      case 'cancel-add-field':
        renderProfessionFields();
        break;
    }
  });

  const zone = modal.querySelector('[data-role="avatar-paste-zone"]');
  const preview = modal.querySelector('[data-role="avatar-preview"]');
  zone.addEventListener('click', () => zone.focus());

  clipboardImageHandler = event => {
    const image = Array.from(event.clipboardData?.files || [])
      .find(item => item.type.startsWith('image/'));
    if (!image) {
      return;
    }
    event.preventDefault();
    pastedImage = image;
    if (imagePreviewUrl) {
      URL.revokeObjectURL(imagePreviewUrl);
    }
    imagePreviewUrl = URL.createObjectURL(image);
    preview.src = imagePreviewUrl;
    preview.hidden = false;
    zone.innerHTML = `${uiIcon('📋')} ${esc(`Pasted image: ${image.name || 'clipboard.png'}`)}`;
  };

  renderProfessionFields();
}

function readingListModal(list) {
  const editing = Boolean(list);
  showModal(editing ? 'Edit reading list' : 'New reading list', `
    <div class="field"><label>Name</label><input name="name" type="text" required maxlength="150" value="${esc(list?.name || '')}"></div>
    <div class="field"><label>Description</label><textarea name="description" maxlength="2000">${esc(list?.description || '')}</textarea></div>
  `, async form => {
    const payload = { name: form.get('name').trim(), description: form.get('description').trim() };
    const saved = await api(editing ? `/api/reading-lists/${list.id}` : '/api/reading-lists', {
      method: editing ? 'PUT' : 'POST',
      body: payload
    });
    state.selectedListId = saved.id;
    await refresh();
    toast(editing ? 'List updated.' : 'List created.', 'success');
  }, editing ? 'Save changes' : 'Create list', editing ? '💾' : '➕');
}

function taxonomyModal(kind, item) {
  showModal(`Rename ${TAXONOMY[kind].singular}`, `
    <div class="field"><label>Name</label><input name="name" type="text" required maxlength="150" value="${esc(item.name)}"></div>
  `, async form => {
    await api(`${TAXONOMY[kind].path}/${item.id}`, {
      method: 'PUT',
      body: { name: form.get('name').trim() }
    });
    await refresh();
    toast('Renamed.', 'success');
  });
}

async function handleClick(event) {
  const target = event.target.closest('[data-action]');
  if (!target || target.disabled) {
    return;
  }
  const { action } = target.dataset;

  try {
    switch (action) {
      case 'nav':
        state.view = target.dataset.view;
        location.hash = state.view;
        if (state.view === 'lists' && state.lists.length && !state.listDetail) {
          await loadListDetail(state.selectedListId);
        }
        if (state.view === 'people' && !state.peopleSearch.result) {
          await runPeopleSearch(false);
        }
        if (state.view === 'settings') {
          await Promise.all([fetchUpdateStatus(), fetchBackupStatus()]);
          maybeNotifyUpdate(state.updates);
        }
        render();
        break;

      case 'close-modal':
        closeModal();
        break;

      case 'clear-search':
        state.search.params = new URLSearchParams({ page: '1', pageSize: '20' });
        await runSearch();
        break;

      case 'filter-tag': {
        const id = Number(target.dataset.id);
        const forPeople = target.dataset.scope === 'people';
        const params = new URLSearchParams(forPeople ? state.peopleSearch.params : state.search.params);
        params.set('page', '1');
        const ids = paramIds('tagIds', params);
        const next = ids.includes(id) ? ids.filter(value => value !== id) : [...ids, id];
        if (next.length) {
          params.set('tagIds', next.join(','));
        } else {
          params.delete('tagIds');
        }
        if (forPeople) {
          state.peopleSearch.params = params;
          state.selectedPersonId = null;
          state.personDetail = null;
          await runPeopleSearch();
        } else {
          state.search.params = params;
          state.view = 'search';
          location.hash = 'search';
          await runSearch();
        }
        break;
      }

      case 'filter-person': {
        const params = new URLSearchParams({ page: '1', pageSize: '20', personIds: target.dataset.id });
        state.search.params = params;
        state.view = 'search';
        location.hash = 'search';
        await runSearch();
        break;
      }

      case 'people-mode':
        state.peopleMode = target.dataset.mode;
        localStorage.setItem('linkstorage.peopleMode', state.peopleMode);
        render();
        break;

      case 'clear-people-search':
        state.peopleSearch.params = new URLSearchParams({ page: '1', pageSize: '20' });
        state.peopleFilterFields = [];
        state.attributeFilters = [];
        await runPeopleSearch();
        break;

      case 'toggle-people-filter-menu': {
        const menu = document.querySelector('[data-role="people-filter-menu"]');
        menu.hidden = !menu.hidden;
        target.setAttribute('aria-expanded', String(!menu.hidden));
        break;
      }

      case 'add-attribute-filter': {
        syncAttributeFilters(document.getElementById('people-search-form'));
        state.attributeFilters.push({ profession: '', attribute: '', value: '', min: '', max: '' });
        render();
        break;
      }

      case 'remove-attribute-filter': {
        syncAttributeFilters(document.getElementById('people-search-form'));
        state.attributeFilters.splice(Number(target.dataset.index), 1);
        render();
        break;
      }

      case 'add-people-filter': {
        state.peopleSearch.params = readPeopleForm(document.getElementById('people-search-form'));
        const key = target.dataset.filter;
        if (!state.peopleFilterFields.includes(key)) {
          state.peopleFilterFields.push(key);
        }
        render();
        break;
      }

      case 'remove-people-filter': {
        state.peopleSearch.params = readPeopleForm(document.getElementById('people-search-form'));
        const key = target.dataset.filter;
        state.peopleFilterFields = state.peopleFilterFields.filter(field => field !== key);
        state.peopleSearch.params.delete(key);
        render();
        break;
      }

      case 'toggle-person-links': {
        const id = Number(target.dataset.id);
        const panel = document.getElementById(`person-links-${id}`);
        const expanded = !panel.hidden;
        panel.hidden = expanded;
        target.setAttribute('aria-expanded', String(!expanded));
        target.textContent = `${expanded ? 'Show' : 'Hide'} links (${personLinksFor(id).length})`;
        if (expanded) {
          state.expandedPersonIds.delete(id);
        } else {
          state.expandedPersonIds.add(id);
        }
        break;
      }

      case 'people-page':
        state.peopleSearch.params.set('page', target.dataset.page);
        await runPeopleSearch();
        break;

      case 'open-person':
        await loadPersonDetail(Number(target.dataset.id));
        render();
        break;

      case 'back-people':
        state.selectedPersonId = null;
        state.personDetail = null;
        render();
        break;

      case 'page':
        state.search.params.set('page', target.dataset.page);
        await runSearch();
        break;

      case 'check-updates': {
        target.disabled = true;
        try {
          const status = await api('/api/updates/check', { method: 'POST' });
          applyUpdateStatus(status);
          const succeeded = status.check?.succeeded !== false;
          toast(status.check?.message || 'Update check complete.', succeeded ? 'success' : 'error');
        } finally {
          target.disabled = false;
        }
        break;
      }

      case 'download-update': {
        target.disabled = true;
        try {
          const status = await api('/api/updates/download', { method: 'POST' });
          applyUpdateStatus(status);
          if (status.download?.succeeded) {
            toast('Update downloaded.', 'success');
          } else if (status.download?.error) {
            toast(status.download.error, 'error');
          }
        } finally {
          target.disabled = false;
        }
        break;
      }

      case 'install-update': {
        const version = state.updates?.release?.version || '';
        if (!confirm(`Install update${version ? ` ${version}` : ''} and restart LinkStorage?`)) {
          break;
        }
        target.disabled = true;
        try {
          const status = await api('/api/updates/install', { method: 'POST' });
          applyUpdateStatus(status);
          if (status.install?.error) {
            toast(status.install.error, 'error');
            break;
          }
          state.restarting = true;
          state.updates = status;
          applyUpdateStatus(status);
          toast('Installing update and restarting…', 'success');
          waitForRestart();
        } finally {
          target.disabled = false;
        }
        break;
      }

      case 'restore-backup': {
        if (!state.backup?.enabled) {
          const message = 'Backups are not configured. Save enabled backup settings before restoring.';
          setBackupErrors([message]);
          toast(message, 'error');
          break;
        }
        const prompt = 'Restore the latest backup? The local database and uploads will be overwritten and LinkStorage will restart. Changes made after the last backup will be lost.';
        if (!confirm(prompt)) {
          break;
        }
        target.disabled = true;
        try {
          const status = await api('/api/backup/restore', { method: 'POST' });
          state.backup = status;
          state.backupRestarting = true;
          setBackupErrors([]);
          renderBackupStatus();
          toast('Backup restored. Restarting LinkStorage…', 'success');
          waitForBackupRestart();
        } catch (error) {
          target.disabled = false;
          setBackupErrors([error.message]);
          toast(error.message, 'error');
          await fetchBackupStatus();
          renderBackupStatus();
        }
        break;
      }

      case 'new-link':
        linkModal(null);
        break;

      case 'edit-link':
        linkModal(await api(`/api/links/${target.dataset.id}`));
        break;

      case 'delete-link':
        if (confirm('Delete this link?')) {
          await api(`/api/links/${target.dataset.id}`, { method: 'DELETE' });
          await refresh();
          toast('Link deleted.', 'success');
        }
        break;

      case 'add-link-to-list': {
        const card = target.closest('.card');
        const listId = card.querySelector('[data-role="add-to-list"]').value;
        if (!listId) {
          toast('Create a reading list first.', 'error');
          return;
        }
        await api(`/api/reading-lists/${listId}/links`, {
          method: 'POST',
          body: { linkId: Number(target.dataset.id) }
        });
        await refresh();
        toast('Link added to list.', 'success');
        break;
      }

      case 'new-list':
        readingListModal(null);
        break;

      case 'select-list':
        state.selectedListId = Number(target.dataset.id);
        await loadListDetail(state.selectedListId);
        render();
        break;

      case 'edit-list':
        readingListModal(state.listDetail);
        break;

      case 'delete-list':
        if (confirm('Delete this reading list and all its items?')) {
          await api(`/api/reading-lists/${target.dataset.id}`, { method: 'DELETE' });
          state.selectedListId = null;
          state.listDetail = null;
          await refresh();
          toast('Reading list deleted.', 'success');
        }
        break;

      case 'mark-all':
      case 'reset-list':
        await api(`/api/reading-lists/${target.dataset.id}/${action === 'mark-all' ? 'read-all' : 'reset'}`, { method: 'POST' });
        await refresh();
        toast(action === 'mark-all' ? 'All items marked as read.' : 'Progress reset.', 'success');
        break;

      case 'add-link-to-selected-list': {
        const select = document.getElementById('add-link-select');
        if (!select.value) {
          return;
        }
        await api(`/api/reading-lists/${target.dataset.id}/links`, {
          method: 'POST',
          body: { linkId: Number(select.value) }
        });
        await refresh();
        toast('Link added to list.', 'success');
        break;
      }

      case 'remove-item':
        await api(`/api/reading-lists/${target.dataset.listId}/links/${target.dataset.linkId}`, { method: 'DELETE' });
        await refresh();
        toast('Link removed from list.', 'success');
        break;

      case 'new-person':
        personModal(null);
        break;

      case 'edit-person':
        personModal(await api(`/api/people/${target.dataset.id}`));
        break;

      case 'delete-person':
        if (confirm('Delete this person?')) {
          const id = Number(target.dataset.id);
          if (state.selectedPersonId === id) {
            state.selectedPersonId = null;
            state.personDetail = null;
          }
          await api(`/api/people/${id}`, { method: 'DELETE' });
          await refresh();
          toast('Person deleted.', 'success');
        }
        break;

      case 'create-list-item':
        await createListItem(target);
        break;

      case 'edit-taxonomy':
        taxonomyModal(target.dataset.kind, { id: target.dataset.id, name: target.dataset.name });
        break;

      case 'delete-taxonomy':
        if (confirm('Delete this entry?')) {
          await api(`${TAXONOMY[target.dataset.kind].path}/${target.dataset.id}`, { method: 'DELETE' });
          await refresh();
          toast('Entry deleted.', 'success');
        }
        break;
    }
  } catch (error) {
    toast(error.message, 'error');
  }
}

async function handleSubmit(event) {
  const form = event.target;

  if (form.id === 'people-search-form') {
    event.preventDefault();
    state.peopleSearch.params = readPeopleForm(form);
    state.selectedPersonId = null;
    state.personDetail = null;
    try {
      await runPeopleSearch();
    } catch (error) {
      toast(error.message, 'error');
    }
    return;
  }

  if (form.id === 'search-form') {
    event.preventDefault();
    const params = new URLSearchParams();
    const query = form.elements.q.value.trim();
    if (query) {
      params.set('q', query);
    }
    for (const name of ['tagIds', 'personIds', 'linkTypeIds', 'topicIds']) {
      const ids = Array.from(form.querySelectorAll(`input[name="${name}"]:checked`)).map(input => input.value);
      if (ids.length) {
        params.set(name, ids.join(','));
      }
    }
    if (form.elements.readingListId.value) {
      params.set('readingListId', form.elements.readingListId.value);
    }
    if (form.elements.readStatus.value !== 'all') {
      params.set('readStatus', form.elements.readStatus.value);
    }
    params.set('page', '1');
    params.set('pageSize', '20');
    state.search.params = params;
    try {
      await runSearch();
    } catch (error) {
      toast(error.message, 'error');
    }
    return;
  }

  if (form.id === 'backup-settings-form') {
    event.preventDefault();
    const values = readBackupForm(form);
    const errors = validateBackupSettings(values);
    if (errors.length) {
      setBackupErrors(errors);
      toast(errors[0], 'error');
      return;
    }
    setBackupErrors([]);
    const submit = form.querySelector('[type="submit"]');
    if (submit) {
      submit.disabled = true;
    }
    try {
      const status = await api('/api/backup/settings', { method: 'PUT', body: backupSettingsPayload(values) });
      state.backup = status;
      renderBackupStatus();
      const formEl = document.getElementById('backup-settings-form');
      if (formEl) {
        formEl.outerHTML = renderBackupSettingsForm(state.backup);
      }
      toast('Backup settings saved.', 'success');
    } catch (error) {
      setBackupErrors([error.message]);
      toast(error.message, 'error');
    } finally {
      if (submit) {
        submit.disabled = false;
      }
    }
    return;
  }

  if (form.id === 'update-settings-form') {
    event.preventDefault();
    const submit = form.querySelector('[type="submit"]');
    const notificationsEnabled = form.elements.notificationsEnabled.checked;
    try {
      if (notificationsEnabled) {
        if (!('Notification' in window)) {
          throw new Error('Browser notifications are not supported in this browser.');
        }
        if (Notification.permission === 'default') {
          await Notification.requestPermission();
        }
        if (Notification.permission !== 'granted') {
          throw new Error('Browser notifications are not allowed. Allow them in the browser settings and try again.');
        }
      }
      const payload = {
        checkMode: form.elements.checkMode.value,
        checkIntervalMinutes: Number(form.elements.checkIntervalMinutes.value) || 60,
        notificationsEnabled,
        downloadFolder: form.elements.downloadFolder.value.trim()
      };
      if (submit) {
        submit.disabled = true;
      }
      const status = await api('/api/updates/settings', { method: 'PUT', body: payload });
      applyUpdateStatus(status);
      toast('Update settings saved.', 'success');
    } catch (error) {
      toast(error.message, 'error');
    } finally {
      if (submit) {
        submit.disabled = false;
      }
    }
    return;
  }

  const kind = form.dataset.taxonomy;
  if (kind) {
    event.preventDefault();
    const name = form.elements.name.value.trim();
    if (!name) {
      return;
    }
    try {
      await api(TAXONOMY[kind].path, { method: 'POST', body: { name } });
      await refresh();
      toast('Entry added.', 'success');
    } catch (error) {
      toast(error.message, 'error');
    }
  }
}

async function handleChange(event) {
  const input = event.target;
  if (input.closest('#update-settings-form')) {
    if (input.name === 'checkMode') {
      const form = input.closest('form');
      const intervalField = form.querySelector('[data-role="interval-field"]');
      const intervalInput = form.elements.checkIntervalMinutes;
      const show = input.value === 'interval';
      if (intervalField) {
        intervalField.hidden = !show;
      }
      if (intervalInput) {
        intervalInput.disabled = !show;
      }
    }
    return;
  }
  if (input.matches('[data-role="list-items"] input[type="checkbox"]')) {
    updateCheckboxSummary(input.closest('.filter-group'));
    return;
  }
  if (input.dataset.action !== 'toggle-read') {
    return;
  }
  try {
    await api(`/api/reading-lists/${input.dataset.listId}/links/${input.dataset.linkId}`, {
      method: 'PATCH',
      body: { isRead: input.checked }
    });
    await refresh();
    toast(input.checked ? 'Marked as read.' : 'Marked as unread.', 'success');
  } catch (error) {
    input.checked = !input.checked;
    toast(error.message, 'error');
  }
}

function handleInput(event) {
  const input = event.target;
  if (input.dataset?.role === 'list-filter') {
    applyListFilter(input.closest('.filter-group'));
    return;
  }
  if (input.dataset?.role === 'taxonomy-filter') {
    applyTaxonomyFilter(input.closest('[data-role="taxonomy-panel"]'));
    return;
  }
  if (input.dataset?.role !== 'attribute-profession') {
    return;
  }
  const index = input.closest('.attribute-filter')?.dataset.index;
  const list = index === undefined ? null : document.getElementById(`attribute-options-${index}`);
  if (!list) {
    return;
  }
  list.innerHTML = attributeOptionsFor(input.value)
    .map(attribute => `<option value="${esc(attribute)}"></option>`).join('');
}

function handleKeydown(event) {
  if (event.key !== 'Enter' || event.target.dataset?.role !== 'list-filter') {
    return;
  }
  const createButton = event.target.closest('.filter-group')?.querySelector('[data-action="create-list-item"]');
  if (createButton && !createButton.hidden) {
    event.preventDefault();
    createButton.click();
  }
}

document.addEventListener('click', handleClick);
document.addEventListener('submit', handleSubmit);
document.addEventListener('change', handleChange);
document.addEventListener('input', handleInput);
document.addEventListener('keydown', handleKeydown);

async function boot() {
  const hash = location.hash.slice(1);
  if (VIEWS.some(([id]) => id === hash)) {
    state.view = hash;
  }

  try {
    await loadAll();
    state.peopleFilterFields = PEOPLE_FILTERS
      .filter(([key]) => state.peopleSearch.params.has(key))
      .map(([key]) => key);
    if (state.selectedListId) {
      await loadListDetail(state.selectedListId);
    }
    if (state.view === 'search') {
      await runSearch(false);
    }
    if (state.view === 'people') {
      await runPeopleSearch(false);
    }
    await fetchUpdateStatus();
    if (state.view === 'settings') {
      await fetchBackupStatus();
    }
    maybeNotifyUpdate(state.updates);
    render();
    if (!updatePollTimer) {
      updatePollTimer = setInterval(pollUpdates, 30000);
    }
    if (!backupPollTimer) {
      backupPollTimer = setInterval(pollBackupStatus, 30000);
    }
    if (!connectionPollTimer) {
      connectionPollTimer = setInterval(checkServerConnection, 10000);
    }
  } catch (error) {
    viewEl.innerHTML = `<div class="empty">Unable to load data: ${esc(error.message)}</div>`;
  }
}

boot();
