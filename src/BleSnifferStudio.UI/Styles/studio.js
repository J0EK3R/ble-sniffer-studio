// Browser helpers of the UI (loaded once by the main layout, in the browser and in the desktop WebView).
//
// copy:     clipboard that also works over plain HTTP from another PC, where navigator.clipboard does not exist
// setTheme: dark / light / system, remembered in localStorage (the head script of every page applies it before painting)
// help:     language choice (getHelpLang / setHelpLang, localStorage "bss-help-lang"), browserLanguage, history back / forward, scroll to top
// post:     submits a hidden form (the token regenerate needs a real HTTP response that can set the session cookie)
window.studio = {
  copy: async function (text) {
    // secure contexts (https, localhost): the modern API
    try {
      if (window.isSecureContext && navigator.clipboard) {
        await navigator.clipboard.writeText(text);
        return true;
      }
    } catch (e) { /* denied: try the fallback */ }
    // plain HTTP: a selected off-screen text area and the copy command
    try {
      var area = document.createElement('textarea');
      area.value = text;
      area.setAttribute('readonly', '');
      area.style.cssText = 'position:fixed;left:-9999px;top:0;opacity:0';
      document.body.appendChild(area);
      area.select();
      area.setSelectionRange(0, text.length);
      var ok = document.execCommand('copy');
      document.body.removeChild(area);
      return ok;
    } catch (e) { return false; }
  },
  getTheme: function () {
    try { return localStorage.getItem('bss-theme') || 'system'; } catch (e) { return 'system'; }
  },
  setTheme: function (theme) {
    try {
      if (theme === 'dark' || theme === 'light') {
        localStorage.setItem('bss-theme', theme);
        document.documentElement.setAttribute('data-theme', theme);
      } else {
        localStorage.removeItem('bss-theme');
        document.documentElement.removeAttribute('data-theme');
      }
    } catch (e) { /* storage blocked: the choice only lasts for this page */ }
  },
  getHelpLang: function () {
    try {
      var v = localStorage.getItem('bss-help-lang');
      return v === 'de' || v === 'en' ? v : 'auto';
    } catch (e) { return 'auto'; }
  },
  setHelpLang: function (lang) {
    try {
      if (lang === 'de' || lang === 'en') { localStorage.setItem('bss-help-lang', lang); }
      else { localStorage.removeItem('bss-help-lang'); }
    } catch (e) { /* storage blocked: the choice only lasts for this page */ }
  },
  browserLanguage: function () {
    return ((navigator.language || 'en') + '').toLowerCase().indexOf('de') === 0 ? 'de' : 'en';
  },
  historyBack: function () { history.back(); },
  historyForward: function () { history.forward(); },
  helpTop: function () {
    var area = document.querySelector('.content');
    if (area) { area.scrollTop = 0; }
  },
  post: function (url, fields) {
    var form = document.createElement('form');
    form.method = 'post';
    form.action = url;
    Object.keys(fields).forEach(function (name) {
      var input = document.createElement('input');
      input.type = 'hidden';
      input.name = name;
      input.value = fields[name];
      form.appendChild(input);
    });
    document.body.appendChild(form);
    form.submit();
  }
};
