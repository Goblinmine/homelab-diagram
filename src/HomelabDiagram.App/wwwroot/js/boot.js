// Starts the editor (index.html loads Blazor with autostart="false"), after checking that this browser can run it,
// and says what went wrong when it doesn't start, instead of "Loading the editor…" for ever.
// - The .NET runtime needs WebAssembly with SIMD and exception handling with exnref (Chrome/Edge 137, Firefox 131,
//   Safari 18.4). Without them it stops with an error that only the console shows.
// - Any other failure before the editor appears (the runtime, Program.cs) shows its message here, to be reported.
// Plain old JavaScript on purpose: this has to run in the browsers it turns away.
(function () {
    // The same probes as the runtime's dotnet.js (.NET 11), so the check passes exactly when the runtime would.
    function hasWasm() {
        return typeof WebAssembly === 'object' && typeof WebAssembly.validate === 'function';
    }
    function hasSimd() {
        try {
            return WebAssembly.validate(new Uint8Array([0, 97, 115, 109, 1, 0, 0, 0, 1, 5, 1, 96, 0, 1, 123, 3, 2, 1, 0,
                10, 10, 1, 8, 0, 65, 0, 253, 15, 253, 98, 11]));
        } catch (e) { return false; }
    }
    function hasExnref() {
        try {
            var bin = atob('AGFzbQEAAAABBAFgAAADAgEAChABDgACaR9AAQMAAAsACxoL');
            var bytes = new Uint8Array(bin.length);
            for (var i = 0; i < bin.length; i++) bytes[i] = bin.charCodeAt(i);
            new WebAssembly.Module(bytes);
            return true;
        } catch (e) { return false; }
    }

    var ua = navigator.userAgent;
    var isEdge = /\bEdg\//.test(ua);   // desktop Edge, where Microsoft documents its enhanced security mode
    var isIos = /iPhone|iPad|iPod/.test(ua) || (/Macintosh/.test(ua) && navigator.maxTouchPoints > 1);

    function el(tag, className, text) {
        var e = document.createElement(tag);
        if (className) e.className = className;
        if (text) e.textContent = text;
        return e;
    }

    // Replaces "Loading the editor…" (#boot, which Blazor removes when the editor first renders) with a box:
    // title, what happened, what to do, the error, a Reload button. The first problem wins: later ones follow from it.
    function show(title, what, steps, details) {
        var bar = document.getElementById('blazor-error-ui');
        if (bar) bar.style.display = 'none';
        var boot = document.getElementById('boot');
        if (!boot || boot.querySelector('.boot-problem')) return;
        var box = el('div', 'boot-problem');
        box.setAttribute('role', 'alert');
        box.appendChild(el('h1', null, title));
        box.appendChild(el('p', null, what));
        if (steps.length) {
            var list = el('ul');
            for (var i = 0; i < steps.length; i++) list.appendChild(el('li', null, steps[i]));
            box.appendChild(list);
        }
        if (details) box.appendChild(el('pre', 'boot-details', details));
        var reload = el('button', 'btn primary', 'Reload');
        reload.type = 'button';
        reload.onclick = function () { location.reload(); };
        box.appendChild(reload);
        boot.removeAttribute('role');
        boot.className = 'boot failed';   // not :has(): the browsers this turns away may not know it
        boot.textContent = '';
        boot.appendChild(box);
    }

    var edgeStep = 'Microsoft Edge: its enhanced security can keep the editor from starting. In Settings → Privacy, ' +
        'search and services → Security → Enhance your security on the web, add this site as an exception or turn ' +
        'the setting off, then reload.';
    var updateStep = isIos
        ? 'Update to iOS or iPadOS 18.4 or later. Every browser on iPhone and iPad uses Safari\'s engine, so another browser won\'t help.'
        : 'Update the browser: the editor needs Chrome or Edge 137, Firefox 131, Safari 18.4 or newer.';

    var missing = !hasWasm() ? 'WebAssembly'
        : !hasExnref() ? 'WebAssembly exception handling'
        : !hasSimd() ? 'WebAssembly SIMD'
        : null;

    if (missing) {
        var steps = [];
        if (isEdge) steps.push(edgeStep);
        if (missing === 'WebAssembly' && isIos)
            steps.push('Lockdown Mode turns WebAssembly off: exclude this site in Settings → Privacy & Security → ' +
                'Lockdown Mode → Configure Web Browsing.');
        if (missing === 'WebAssembly' && !isEdge && !isIos)
            steps.push('Check that WebAssembly isn\'t turned off by a setting, an extension or a company policy.');
        steps.push(updateStep);
        show('This browser can\'t run the editor',
            missing === 'WebAssembly'
                ? 'WebAssembly is turned off or not available here. The editor runs on it.'
                : 'It doesn\'t support ' + missing + ', which the editor needs.',
            steps, null);
        return;
    }

    // Failures while starting. Blazor.start() doesn't reject when the runtime fails (the error escapes as an
    // unhandled rejection), and an exception in Program.cs only logs to the console and shows the error bar.
    // So until the editor appears: keep the last console error, and show it when either happens.
    var lastError = null;
    var consoleError = console.error;
    console.error = function () {
        try { lastError = Array.prototype.map.call(arguments, describe).join(' '); } catch (e) { }
        return consoleError.apply(console, arguments);
    };
    function describe(x) {
        if (x && x.message) return x.stack && x.stack.indexOf(x.message) >= 0 ? x.stack : x.message + '\n' + (x.stack || '');
        return String(x);
    }
    function failed(details) {
        if (!document.getElementById('boot')) return;
        show('The editor couldn\'t start',
            'Your last autosave is kept. If reloading doesn\'t help, please report the message below.',
            isEdge ? [edgeStep] : [], details || lastError || 'No message: see the browser console (F12).');
    }
    function onRejection(e) { failed(describe(e.reason)); }
    function onError(e) { failed(describe(e.error || e.message)); }
    window.addEventListener('unhandledrejection', onRejection);
    window.addEventListener('error', onError);
    var bar = document.getElementById('blazor-error-ui');
    var barWatch = new MutationObserver(function () { if (bar.style.display !== 'none') failed(null); });
    if (bar) barWatch.observe(bar, { attributes: true, attributeFilter: ['style'] });

    // The editor is there (Blazor replaced #boot): errors are the editor's own from now on.
    var appWatch = new MutationObserver(function () {
        if (document.getElementById('boot')) return;
        appWatch.disconnect();
        barWatch.disconnect();
        window.removeEventListener('unhandledrejection', onRejection);
        window.removeEventListener('error', onError);
        console.error = consoleError;
    });
    appWatch.observe(document.getElementById('app'), { childList: true });

    if (typeof Blazor === 'undefined') failed('_framework/blazor.webassembly.js didn\'t load: check the network tab (F12).');
    else Blazor.start().catch(function (err) { failed(describe(err)); });
})();
