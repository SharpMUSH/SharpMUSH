// Small layout helpers for the responsive shell.
window.sharpmushLayout = {
	// True when the shell is in "touch chrome" mode (off-canvas drawer + bottom nav rather
	// than the desktop sidebar), so the hamburger opens the drawer instead of toggling the
	// desktop rail.
	isTouchChrome: function () {
		return window.matchMedia(this.touchChromeQuery).matches;
	},

	// The inner size of a scrolling element, [width, height], for a view that fits its content to it.
	viewportSize: function (element) {
		return element ? [element.clientWidth, element.clientHeight] : [0, 0];
	},
	// Where a point in the window (clientX, clientY) falls in element as drawn, scaled and scrolled: [x, y] from
	// its top left corner.
	offsetIn: function (element, clientX, clientY) {
		if (!element) return null;
		const box = element.getBoundingClientRect();
		return [clientX - box.left, clientY - box.top];
	},

	// The key is data, never a selector. Only a control rendered by this authorized page can match.
	focusConfigurationOption: function (key) {
		const row = Array.from(document.querySelectorAll('[data-config-option]'))
			.find(element => element.dataset.configOption === key);
		if (!row) return false;
		for (const previous of document.querySelectorAll('[data-config-selected]')) previous.removeAttribute('data-config-selected');
		row.setAttribute('data-config-selected', 'true');
		let details = row.closest('details');
		while (details) { details.open = true; details = details.parentElement?.closest('details'); }
		row.scrollIntoView({ block: 'center', behavior: document.documentElement?.dataset.reduceMotion === 'on' || window.matchMedia('(prefers-reduced-motion: reduce)').matches ? 'auto' : 'smooth' });
		const control = Array.from(row.querySelectorAll('input:not([type="hidden"]), select, textarea, button, [tabindex]'))
			.find(element => !element.disabled && element.getAttribute('aria-disabled') !== 'true');
		if (control) control.focus({ preventScroll: true });
		else { row.setAttribute('tabindex', '-1'); row.focus({ preventScroll: true }); }
		return true;
	},

	// A modal (the image viewer) remembers what opened it and hands focus back when it closes, so a
	// keyboard user is not dropped on <body>. A stack: a modal opened from another (a picture from the
	// character sheet) hands focus back to the sheet, and the sheet then to what opened it.
	_focusReturns: [],

	rememberFocus: function () {
		const active = document.activeElement;
		this._focusReturns.push(active && typeof active.focus === 'function' && active !== document.body ? active : null);
		// A modal closed some other way than restoreFocus leaves its entry behind; nesting is never this deep.
		if (this._focusReturns.length > 8) this._focusReturns.shift();
	},

	restoreFocus: function () {
		const target = this._focusReturns.pop();
		if (target && target.isConnected) {
			target.focus();
		}
	},

	// Touch chrome's off-canvas panels (the menu drawer, a section's panel) behave as a dialog while open:
	// focus moves to the panel's first control, the rest of the shell is inert, and Escape closes it through
	// dotnetRef's CloseMobilePanelsFromKey. Closing hands focus back to what opened it, unless the page changed
	// (the new page takes focus for its heading). Nothing happens on a desktop, where the panels are columns.
	openPanel: function (selector, dotnetRef) {
		const panel = document.querySelector(selector);
		const shell = panel && panel.closest('.phosphor-shell');
		if (!shell || !this.isTouchChrome()) return;
		// One panel replacing another (the drawer opening a section's panel) keeps the first one's opener.
		if (this._panelOpen) this._releasePanel();
		else this.rememberFocus();
		this._panelInert = Array.from(shell.children)
			.filter(child => !child.contains(panel) && !child.classList.contains('phosphor-nav-backdrop') && !child.inert);
		this._panelInert.forEach(child => { child.inert = true; });
		this._panelKey = event => {
			if (event.key !== 'Escape') return;
			event.preventDefault();
			dotnetRef.invokeMethodAsync('CloseMobilePanelsFromKey').catch(() => { });
		};
		document.addEventListener('keydown', this._panelKey);
		this._panelOpen = true;
		this._panelEl = panel;
		this.focusFirst(panel);
	},

	closePanel: function (restore) {
		if (!this._panelOpen) return;
		this._releasePanel();
		this._panelOpen = false;
		const panel = this._panelEl;
		this._panelEl = null;
		if (restore) {
			this.restoreFocus();
			return;
		}
		this._focusReturns.pop();
		// A page change: Blazor's FocusOnNavigate tried the new page's h1 while the page was still inert, and
		// could not focus it, so focus is still on the link in the panel, which is about to be hidden.
		const active = document.activeElement;
		if (!active || active === document.body || !active.isConnected || (panel && panel.contains(active))) {
			const heading = document.querySelector('#main-content h1') || document.querySelector('h1');
			if (heading) {
				if (!heading.hasAttribute('tabindex')) heading.setAttribute('tabindex', '-1');
				heading.focus();
			}
		}
	},

	// The layout that opened a panel is going away with it still open (a page with a layout of its own): let
	// go of the shell, the Escape key and the opener's focus slot, and move focus nowhere, since the new
	// layout's page takes it.
	dropPanel: function () {
		if (!this._panelOpen) return;
		this._releasePanel();
		this._panelOpen = false;
		this._panelEl = null;
		this._focusReturns.pop();
	},

	_releasePanel: function () {
		(this._panelInert || []).forEach(child => { child.inert = false; });
		this._panelInert = null;
		document.removeEventListener('keydown', this._panelKey);
		this._panelKey = null;
	},

	// PopoverMenu: the panel (popover="auto") opens in the top layer, hung from its button by CSS anchor positioning.
	// Opened with focus on its button (the keyboard, or a click that focused the button), focus moves to the panel's
	// first control; a click that kept focus in a text field (the format menu's mousedown is prevented) leaves it there.
	// Closed with focus in the panel, or lost to the page, focus goes back to the button. The browser closes the panel
	// itself on a click outside it (light dismiss) and tells dotnetRef's CloseFromBrowser. Each open panel is kept,
	// innermost last, for the Escape key and the button (_menuKey, _menuPress).
	menuOpen: function (wrap, panel, dotnetRef) {
		if (!wrap || !panel || typeof panel.showPopover !== 'function') return;
		const button = this._menuButton(wrap, panel);
		if (!panel._menuToggle) {
			panel._menuToggle = event => {
				if (event.newState !== 'closed') return;
				this._forgetPopover(panel);
				if (panel._menuClosing) return;
				const pending = panel._menuRef && panel._menuRef.invokeMethodAsync('CloseFromBrowser');
				if (pending && typeof pending.catch === 'function') pending.catch(() => { });
			};
			panel.addEventListener('beforetoggle', panel._menuToggle);
		}
		panel._menuRef = dotnetRef;
		if (!panel.matches(':popover-open')) {
			try {
				panel.showPopover(button ? { source: button } : undefined);
			} catch (e) {
				return;
			}
		}
		const context = this._takeContext(button);
		if (context) this._contextPlace(panel, context.x, context.y);
		else this._placeMenu(panel, button);
		panel._contextBack = context ? context.back : null;
		this._forgetPopover(panel);
		this._popovers.push({ panel, button, unfit: this._fitPlaySettings(wrap, panel) });
		if (!this._popoverKey) {
			this._popoverKey = event => this._menuKey(event);
			this._popoverScroll = event => this._menuScroll(event);
			window.addEventListener('keydown', this._popoverKey, true);
			window.addEventListener('scroll', this._popoverScroll, true);
			window.addEventListener('resize', this._popoverScroll);
		}
		// Kept for the page's life: the click after a press that closed the last menu still has to be stopped.
		if (!this._popoverPress) {
			this._popoverPress = event => this._menuPress(event);
			window.addEventListener('pointerdown', this._popoverPress, true);
			window.addEventListener('click', event => this._menuClick(event), true);
		}
		if (panel.contains(document.activeElement)) return;
		if (!wrap.contains(document.activeElement) && !(context && context.keyboard)) return;
		// A tip's button (the (i) beside an option, popovertarget) is not where the menu starts.
		const first = Array.from(panel.querySelectorAll('button:not([disabled]), a[href], input:not([disabled]), select:not([disabled]), textarea:not([disabled])'))
			.find(control => !control.hasAttribute('popovertarget'));
		if (first) first.focus();
	},

	menuClose: function (wrap, panel) {
		if (!panel) return;
		const active = document.activeElement;
		const lost = !active || active === document.body || panel.contains(active);
		if (panel.matches && panel.matches(':popover-open')) {
			panel._menuClosing = true;
			try { panel.hidePopover(); } catch (e) { /* already closed */ }
			panel._menuClosing = false;
		}
		this._forgetPopover(panel);
		// Opened by the menu key from a row, focus goes back to the row rather than to the menu's hidden button.
		const back = panel._contextBack;
		panel._contextBack = null;
		if (!lost) return;
		if (back && back.isConnected) {
			back.focus();
			return;
		}
		if (!wrap) return;
		const button = this._menuButton(wrap, panel);
		if (button) button.focus();
	},

	// The menu's own button: the wrapper's first button outside the panel.
	_menuButton: function (wrap, panel) {
		return Array.from(wrap.querySelectorAll('button')).find(b => !panel.contains(b)) || null;
	},

	// Where an Origin pair (data-anchor-origin, data-transform-origin: "bottom-right") puts the panel: the point
	// on the button the first names meets the panel's point the second names. With anchor positioning the browser
	// follows the button and turns the panel round where the screen runs out (shell.css); without it the panel is
	// placed once from the button's box, kept on the screen, and closes on a scroll or a resize (_menuScroll).
	_placeMenu: function (panel, button, origin) {
		if (!button) return;
		const [ay, ax] = ((origin && origin.anchor) || panel.dataset.anchorOrigin || 'bottom-right').split('-');
		const [ty, tx] = ((origin && origin.transform) || panel.dataset.transformOrigin || 'top-right').split('-');
		const vertical = { top: 'top', center: 'center', bottom: 'bottom' };
		const horizontal = { left: 'left', center: 'center', right: 'right' };
		const style = panel.style;
		['top', 'bottom', 'left', 'right', 'translate'].forEach(name => style.removeProperty(name));
		if (this.supportsAnchors()) {
			if (!button._menuAnchor) {
				button._menuAnchor = '--kit-menu-' + (++this._menuAnchors);
				button.style.setProperty('anchor-name', button._menuAnchor);
			}
			style.setProperty('position-anchor', button._menuAnchor);
			style.setProperty(ty === 'bottom' ? 'bottom' : 'top', `anchor(${vertical[ay] || 'bottom'})`);
			style.setProperty(tx === 'right' ? 'right' : 'left', `anchor(${horizontal[ax] || 'right'})`);
			const shift = [tx === 'center' ? '-50%' : '0px', ty === 'center' ? '-50%' : '0px'];
			if (tx === 'center' || ty === 'center') style.setProperty('translate', shift.join(' '));
			// A panel centred on its button along an axis is not turned over along it: the flip would move it to the
			// far side of the screen, away from the button (the language list beside the rail's globe). It is moved
			// onto the screen below instead, staying beside the button.
			const flips = [ty === 'center' ? null : 'flip-block', tx === 'center' ? null : 'flip-inline'].filter(Boolean);
			style.setProperty('position-try-fallbacks', flips.length === 2 ? 'flip-block, flip-inline, flip-block flip-inline' : flips[0] || 'none');
			panel._menuShift = shift;
			const frame = window.requestAnimationFrame || (callback => callback());
			frame(() => this._nudgeMenu(panel));
			return;
		}
		const spot = this.menuSpot(ay, ax, ty, tx, button.getBoundingClientRect(), panel.getBoundingClientRect(),
			{ width: window.innerWidth, height: window.innerHeight });
		style.setProperty('left', spot.left + 'px');
		style.setProperty('top', spot.top + 'px');
	},

	_menuAnchors: 0,

	supportsAnchors: function () {
		return !!(window.CSS && window.CSS.supports && window.CSS.supports('anchor-name: --a'));
	},

	// Without anchor positioning: the panel's top left corner for an Origin pair, turned to the other side of the
	// button where it would run off the screen, then kept on it.
	menuSpot: function (ay, ax, ty, tx, button, panel, view) {
		const point = (side, start, size) => side === 'start' ? start : side === 'end' ? start + size : start + size / 2;
		const offset = (side, length) => side === 'start' ? 0 : side === 'end' ? length : length / 2;
		const mirror = { start: 'end', end: 'start', center: 'center' };
		const axis = (anchor, transform, start, size, length, room) => {
			let spot = point(anchor, start, size) - offset(transform, length);
			if (spot < 0 || spot + length > room) {
				const other = point(mirror[anchor], start, size) - offset(mirror[transform], length);
				if (other >= 0 && other + length <= room) spot = other;
			}
			return Math.max(0, Math.min(spot, room - length));
		};
		const v = { top: 'start', center: 'center', bottom: 'end' };
		const h = { left: 'start', center: 'center', right: 'end' };
		return {
			top: axis(v[ay] || 'end', v[ty] || 'start', button.top, button.height, panel.height, view.height),
			left: axis(h[ax] || 'end', h[tx] || 'end', button.left, button.width, panel.width, view.width),
		};
	},

	// Play's settings menu (data-fit-play-settings) scrolls inside the part of the screen still visible below it, and
	// with the on-screen keyboard up it moves up into that part, so its lower buttons stay in reach. Returns the
	// function that undoes it, called when the menu closes (_forgetPopover).
	_fitPlaySettings: function (wrap, panel) {
		const body = panel.querySelector('[data-fit-play-settings]');
		if (!body) return;
		const viewport = window.visualViewport;
		const touchLandscape = matchMedia('(orientation: landscape) and (any-pointer: coarse)');
		const iPad = /iPad/.test(navigator.userAgent)
			|| (navigator.platform === 'MacIntel' && navigator.maxTouchPoints > 1);
		let frame = 0;
		const update = () => {
			if (!body.isConnected) return;
			const height = viewport?.height ?? window.innerHeight;
			const keyboard = !!viewport && viewport.scale < 1.1 && window.innerHeight - height > this.keyboardGap;
			const ipadKeyboard = keyboard && iPad && touchLandscape.matches;
			// Safari pans its visual viewport to focus the numeric input, but the detached popover
			// stays in the fixed layer. Use that layer's origin and leave room for the keyboard accessory strip.
			const top = ipadKeyboard ? 0 : (viewport?.offsetTop ?? 0);
			const bottom = top + height - (ipadKeyboard ? 56 : 0);
			const previousShift = Number.parseFloat(body.style.translate.split(' ')[1]) || 0;
			const anchor = body.getBoundingClientRect().top - previousShift;
			const fittedTop = Math.max(top, Math.min(anchor, bottom - 96));
			const shift = Math.round(fittedTop - anchor);
			body.style.translate = shift ? `0px ${shift}px` : '';
			body.style.setProperty('--play-settings-height', `${Math.max(1, Math.floor(bottom - fittedTop - 12))}px`);
		};
		const fit = () => {
			cancelAnimationFrame(frame);
			frame = requestAnimationFrame(() => { frame = requestAnimationFrame(update); });
		};
		const resize = new ResizeObserver(fit);
		if (wrap) resize.observe(wrap);
		viewport?.addEventListener('resize', fit);
		viewport?.addEventListener('scroll', fit);
		window.addEventListener('resize', fit);
		panel.addEventListener('focusin', fit);
		panel.addEventListener('focusout', fit);
		fit();
		return () => {
			cancelAnimationFrame(frame);
			resize.disconnect();
			viewport?.removeEventListener('resize', fit);
			viewport?.removeEventListener('scroll', fit);
			window.removeEventListener('resize', fit);
			panel.removeEventListener('focusin', fit);
			panel.removeEventListener('focusout', fit);
			body.style.translate = '';
			body.style.removeProperty('--play-settings-height');
		};
	},

	_forgetPopover: function (panel) {
		this._popovers = (this._popovers || []).filter(entry => {
			if (entry.panel !== panel && entry.panel.isConnected !== false) return true;
			entry.unfit?.();
			return false;
		});
		if (this._popovers.length === 0 && this._popoverKey) {
			window.removeEventListener('keydown', this._popoverKey, true);
			window.removeEventListener('scroll', this._popoverScroll, true);
			window.removeEventListener('resize', this._popoverScroll);
			this._popoverKey = null;
		}
	},

	_topMenu: function () {
		this._forgetPopover(null);
		return this._popovers[this._popovers.length - 1] || null;
	},

	// Escape closes the innermost open menu wherever focus is: a menu opened with the pointer can leave focus in a
	// text field or the terminal (the format menu keeps it there on purpose, and Safari does not focus a clicked
	// button), where the key would otherwise go to the field as well. Taken before anything else sees it, so only that
	// one menu closes: not an outer menu, a drawer, or Play's channel view. Focus inside that menu's panel is left to
	// the panel's own Escape, a tip open in it (a hover card) to hover-card.js, and a dialog over the page to the dialog.
	_menuKey: function (event) {
		if (event.key !== 'Escape' || event.isComposing || event.defaultPrevented) return;
		const top = this._topMenu();
		if (!top) return;
		const target = event.target;
		if (target && typeof target.closest === 'function') {
			if (top.panel.contains(target)) return;
			if (target.closest('[role="dialog"], .mud-dialog-container')) return;
		}
		if (top.panel.querySelector('[data-hover-card]:popover-open')) return;
		event.preventDefault();
		event.stopPropagation();
		const wrap = top.panel.parentElement;
		const pending = top.panel._menuRef && top.panel._menuRef.invokeMethodAsync('CloseFromBrowser');
		if (pending && typeof pending.catch === 'function') pending.catch(() => { });
		this.menuClose(wrap, top.panel);
	},

	// A press on an open menu's own button closes it here, and the click that follows is not passed on, so the
	// button's own handler does not open it again. Any other press outside a menu is the browser's light dismiss.
	_menuPress: function (event) {
		this._menuSwallow = null;
		const target = event.target;
		const entry = (this._popovers || []).find(e => e.button && e.button.contains(target));
		if (!entry) return;
		this._menuSwallow = entry.button;
		const pending = entry.panel._menuRef && entry.panel._menuRef.invokeMethodAsync('CloseFromBrowser');
		if (pending && typeof pending.catch === 'function') pending.catch(() => { });
		entry.panel._menuClosing = true;
		try { entry.panel.hidePopover(); } catch (e) { /* already closed */ }
		entry.panel._menuClosing = false;
		this._forgetPopover(entry.panel);
	},

	_menuClick: function (event) {
		const button = this._menuSwallow;
		this._menuSwallow = null;
		if (!button || !button.contains(event.target)) return;
		event.preventDefault();
		event.stopPropagation();
	},

	// Without anchor positioning a placed panel does not follow its button: a scroll outside it, or a resize, closes it.
	// A panel that fits on neither side of its button (a tall list beside a button low on the screen) is moved just
	// enough to be on the screen, as MudPopover did. Measured from where the browser hangs it, so it is measured
	// again whenever the button moves (_menuScroll).
	_nudgeMenu: function (panel) {
		if (!panel.matches(':popover-open') || typeof panel.getBoundingClientRect !== 'function') return;
		const shift = panel._menuShift || ['0px', '0px'];
		const style = panel.style;
		if (shift[0] === '0px' && shift[1] === '0px') style.removeProperty('translate');
		else style.setProperty('translate', shift.join(' '));
		const box = panel.getBoundingClientRect();
		const edge = 8;
		const nudge = (start, end, room) => start < edge ? edge - start : end > room - edge ? Math.max(edge - start, room - edge - end) : 0;
		const dx = nudge(box.left, box.right, window.innerWidth);
		const dy = nudge(box.top, box.bottom, window.innerHeight);
		if (dx || dy) style.setProperty('translate', `calc(${shift[0]} + ${Math.round(dx)}px) calc(${shift[1]} + ${Math.round(dy)}px)`);
	},

	_menuScroll: function (event) {
		if (this.supportsAnchors()) {
			// The browser keeps an open menu on its button; the nudge that kept it on the screen is worked out again.
			if (this._menuRenudge) return;
			this._menuRenudge = true;
			const frame = window.requestAnimationFrame || (callback => callback());
			frame(() => {
				this._menuRenudge = false;
				(this._popovers || []).forEach(entry => this._nudgeMenu(entry.panel));
			});
			return;
		}
		const target = event && event.target;
		(this._popovers || []).slice().forEach(entry => {
			if (target && target.nodeType === 1 && entry.panel.contains(target)) return;
			const pending = entry.panel._menuRef && entry.panel._menuRef.invokeMethodAsync('CloseFromBrowser');
			if (pending && typeof pending.catch === 'function') pending.catch(() => { });
			this.menuClose(null, entry.panel);
		});
	},

	// What a screen reader should hear for a line of game output: its markup read the way a page is read, not its
	// plain text. A picture is its description, a separator its title, a table cell by cell with a stop after
	// each row (and after each field, list item and title), and anything aria-hidden nothing. Whatever drawing is
	// left in the words (a rule of dashes, box characters) goes. Parsed in a template, so nothing in it loads or
	// runs.
	spokenText: function (html) {
		if (typeof html !== 'string') return null;
		const template = document.createElement('template');
		template.innerHTML = html;
		return this.withoutDrawing(this._spoken(template.content));
	},

	_spoken: function (node) {
		if (node.nodeType === 3) return node.data;
		if (node.nodeType !== 1 && node.nodeType !== 11) return '';
		if (node.nodeType === 1) {
			if (node.getAttribute('aria-hidden') === 'true') return '';
			const tag = node.tagName;
			if (tag === 'SCRIPT' || tag === 'STYLE' || tag === 'TEMPLATE') return '';
			if (tag === 'BR' || tag === 'METER') return ' ';
			if (tag === 'IMG') return ' ' + (node.getAttribute('alt') || '') + ' ';
			const label = node.getAttribute('aria-label');
			if (label && node.getAttribute('role') === 'img') return ' ' + label + ' ';
		}
		let said = '';
		for (const child of node.childNodes) said += this._spoken(child);
		if (node.nodeType === 1) {
			const tag = node.tagName;
			// A row, a field's value, a list item, a title or a separator is a phrase of its own: it ends with a
			// stop, so the reader pauses there instead of running it into the next.
			if (tag === 'TR' || tag === 'DD' || tag === 'LI' || tag === 'LEGEND' || tag === 'CAPTION'
				|| node.getAttribute('role') === 'separator') {
				const phrase = this.withoutDrawing(said);
				return phrase === '' || /[.!?:;,]$/.test(phrase) ? ' ' + phrase + ' ' : ' ' + phrase + '. ';
			}
			if (tag === 'TD' || tag === 'TH' || tag === 'DIV' || tag === 'P') return ' ' + said + ' ';
		}
		return said;
	},

	// Drawing in plain words: box and block characters, and a run of four or more of the same mark ("-----",
	// "====", "****"), are dropped; the spaces left are collapsed. Letters, digits and ordinary punctuation stay.
	withoutDrawing: function (text) {
		if (typeof text !== 'string') return '';
		return text
			.replace(/[\u2500-\u259F]+/g, ' ')
			.replace(/([^\p{L}\p{N}\s])\1{3,}/gu, ' ')
			.replace(/\s+/g, ' ')
			.trim();
	},

	// Screen reader mode's review keys, in the command box: Alt and a number reads a recent line again (1 the
	// newest, 0 the tenth), the way MUD clients for screen readers do, without leaving the box. Only while the
	// box says data-review-keys="on"; otherwise the key is the browser's and the keyboard layout's. Installed
	// once per box.
	reviewKeys: function (input, dotnetRef) {
		if (!input || input._reviewKeys) return;
		input._reviewKeys = true;
		input._guideComposing = false;
		input.addEventListener('compositionstart', () => { input._guideComposing = true; });
		input.addEventListener('compositionend', () => { input._guideComposing = false; });
		input.addEventListener('keydown', event => {
			if (input.dataset.reviewKeys !== 'on') return;
			if (!event.altKey || event.ctrlKey || event.metaKey || event.repeat) return;
			const match = /^Digit([0-9])$/.exec(event.code || '');
			if (!match) return;
			event.preventDefault();
			const back = match[1] === '0' ? 10 : Number(match[1]);
			dotnetRef.invokeMethodAsync('ReviewLine', back).catch(() => { });
		});
	},

	terminalInputBusy: function (input) {
		return !input || !input._reviewKeys || input._guideComposing || input.value.length > 0;
	},

	// A tab list that moves with the arrows, Home and End: those keys do not also scroll what it sits in. Every
	// other key, Tab included, is left alone. Installed once per element.
	tabKeys: function (list) {
		if (!list || list._tabKeys) return;
		list._tabKeys = true;
		list.addEventListener('keydown', event => {
			if (['ArrowDown', 'ArrowUp', 'ArrowLeft', 'ArrowRight', 'Home', 'End'].includes(event.key)) event.preventDefault();
		});
	},

	// Custom radio buttons keep native radio keyboard behavior. Resync after Blazor renders
	// an async appearance save, without moving focus away from another control the user chose.
	radioKeys: function (container) {
		if (!container) return;
		const items = group => Array.from(group.querySelectorAll('[role="radio"]'))
			.filter(item => item.closest('[role="radiogroup"]') === group && !item.disabled);
		for (const group of container.querySelectorAll('[role="radiogroup"]')) {
			const radios = items(group);
			const selected = radios.find(item => item.getAttribute('aria-checked') === 'true') || radios[0];
			for (const radio of radios) radio.tabIndex = radio === selected ? 0 : -1;
		}
		if (container._radioFocus && !container._radioFocus.disabled) {
			if (document.activeElement === document.body) container._radioFocus.focus();
			container._radioFocus = null;
		}
		if (container._radioKeys) return;
		container._radioKeys = true;
		container.addEventListener('keydown', event => {
			if (event.altKey || event.ctrlKey || event.metaKey || !['ArrowDown', 'ArrowUp', 'ArrowLeft', 'ArrowRight', 'Home', 'End'].includes(event.key)) return;
			const radio = event.target.closest('[role="radio"]');
			const group = radio?.closest('[role="radiogroup"]');
			if (!group || !container.contains(group)) return;
			const radios = items(group);
			const at = radios.indexOf(radio);
			if (at < 0) return;
			event.preventDefault();
			const next = event.key === 'Home' ? 0 : event.key === 'End' ? radios.length - 1
				: ['ArrowRight', 'ArrowDown'].includes(event.key) ? (at + 1) % radios.length : (at + radios.length - 1) % radios.length;
			container._radioFocus = radios[next];
			radios[next].focus();
			radios[next].click();
		});
	},

	// A popover of actions (the account panel): Up and Down move between its controls, Home and End go to
	// the first and last, wrapping round. Only controls outside an inert part count, so a hidden level is
	// skipped. Installed once per element.
	arrowFocus: function (container) {
		if (!container || container._arrowFocus) return;
		container._arrowFocus = true;
		container.addEventListener('keydown', event => {
			if (!['ArrowDown', 'ArrowUp', 'Home', 'End'].includes(event.key)) return;
			const items = this._arrowItems(container);
			if (items.length === 0) return;
			event.preventDefault();
			const at = items.indexOf(document.activeElement);
			const next = event.key === 'Home' ? 0
				: event.key === 'End' ? items.length - 1
					: event.key === 'ArrowDown' ? (at + 1) % items.length
						: (at <= 0 ? items.length : at) - 1;
			items[next].focus();
		});
	},

	// Scrolls the rail's groups list (list) just enough to show the current page's button clear of the edge
	// fade; a button already in view leaves the list where it is. Only the list moves, never the page.
	revealRailCurrent: function (list) {
		if (!list) return;
		const current = list.querySelector('[aria-current="page"], .phosphor-rail-item--on');
		if (!current) return;
		const room = 20; // the edge fade in shell.css
		const shown = list.getBoundingClientRect();
		const item = current.getBoundingClientRect();
		if (item.top < shown.top + room) list.scrollTop -= shown.top + room - item.top;
		else if (item.bottom > shown.bottom - room) list.scrollTop += item.bottom - (shown.bottom - room);
	},

	// Tells dotnetRef's OnRailScrolled once when the rail's groups list holding button scrolls it out of sight,
	// even in part, so an open pop-out closes rather than point at a button that is not there; while the button
	// shows, the pop-out follows it. When focus is in its list (panelId), it goes back to the button.
	// Returns { dispose }.
	closeOnRailScroll: function (button, panelId, dotnetRef) {
		const list = button && button.closest ? button.closest('.phosphor-rail-groups') : null;
		if (!list) return { dispose: () => { } };
		const scrolled = () => {
			const shown = list.getBoundingClientRect();
			const at = button.getBoundingClientRect();
			if (at.top >= shown.top && at.bottom <= shown.bottom) return;
			list.removeEventListener('scroll', scrolled);
			const panel = document.getElementById(panelId);
			if (panel && panel.contains(document.activeElement)) button.focus({ preventScroll: true });
			const pending = dotnetRef.invokeMethodAsync('OnRailScrolled');
			if (pending && typeof pending.catch === 'function') pending.catch(() => { });
		};
		list.addEventListener('scroll', scrolled, { passive: true });
		return { dispose: () => list.removeEventListener('scroll', scrolled) };
	},

	// Moves focus to the first control of a popover, as when it switches to another level.
	focusFirst: function (container) {
		const items = this._arrowItems(container);
		if (items.length > 0) items[0].focus();
	},

	_arrowItems: function (container) {
		if (!container) return [];
		return Array.from(container.querySelectorAll('button:not([disabled]), a[href]'))
			.filter(item => !item.closest('[inert]'));
	},

	// ⌘K / Ctrl+K opens the command palette (README §10 Q1) from anywhere except a place the reader is
	// typing: the terminal input and every text field keep their keys. One listener for the page; a
	// later registration (a re-rendered shell) replaces the one it answers to.
	// Right-click menus. An element marked data-context-menu opens its own menu in place of the browser's: the menu
	// of the [data-context-trigger] button inside it (a row's "More" button, a portrait's button, or a hidden one for a
	// row that has no button of its own), hung from the pointer rather than the button. The menu key and Shift+F10
	// open it too (the browser sends them as a contextmenu as well), hung from the element; so does a long press
	// where the browser fires contextmenu for one (iOS Safari does not). The browser's menu stays where it is more use:
	// with Shift held, with text selected, in a field, on a plain link, and inside [data-context-skip] (a message's
	// words). A handler that already took the event (the terminal's command menus) keeps it. Installed once, by the shell.
	contextMenus: function () {
		if (this._contextListening || typeof document === 'undefined' || !document.addEventListener) return;
		this._contextListening = true;
		document.addEventListener('contextmenu', event => this._contextMenu(event));
		// The keys that open a menu, remembered for the contextmenu that follows: browsers give that one no sure mark
		// of its own (Chrome sends the focused element's position and a mouse's button).
		document.addEventListener('keydown', event => {
			if (event.key === 'ContextMenu' || (event.key === 'F10' && event.shiftKey)) this._contextKeyAt = Date.now();
		}, true);
	},

	// The host and trigger a contextmenu event opens, or null where the browser's menu stays. Shift keeps the browser's
	// menu for a right-click, but a contextmenu that follows Shift+F10 (keyed) can carry it too.
	contextTarget: function (event, selection, keyed) {
		if (!event || event.defaultPrevented || (event.shiftKey && !keyed)) return null;
		const target = event.target;
		if (!target || typeof target.closest !== 'function') return null;
		const host = target.closest('[data-context-menu]');
		if (!host) return null;
		if (target.closest('input, textarea, select, [contenteditable=""], [contenteditable="true"], [data-context-skip]')) return null;
		const link = target.closest('a[href]');
		if (link && host.contains(link) && !link.hasAttribute('data-context-trigger')) return null;
		if (selection && !selection.isCollapsed && String(selection).trim().length > 0) return null;
		const trigger = host.hasAttribute('data-context-trigger') ? host : host.querySelector('[data-context-trigger]');
		if (!trigger || trigger.disabled) return null;
		return { host, trigger };
	},

	_contextMenu: function (event) {
		const selection = typeof window.getSelection === 'function' ? window.getSelection() : null;
		// The menu key and Shift+F10 come with no pointer (0, 0 in most browsers); the menu hangs from the element. The
		// mark is used up by this event, opened or not, so a later right-click is not taken for a key.
		const keyed = !!this._contextKeyAt && Date.now() - this._contextKeyAt < 1000;
		this._contextKeyAt = 0;
		const found = this.contextTarget(event, selection, keyed);
		if (!found) return;
		event.preventDefault();
		const { host, trigger } = found;
		const keyboard = keyed || (event.button !== 2 && (event.clientX === 0 && event.clientY === 0 || event.pointerType === ''));
		let x = event.clientX;
		let y = event.clientY;
		// What the menu was opened on: the focused row for the keys, the control under the pointer otherwise. Focus
		// goes back there when the menu closes, not to a hidden button. (A host can be display: contents, with no box.)
		const active = document.activeElement;
		const focusable = element => element && element.getAttribute('aria-hidden') !== 'true' ? element : null;
		const on = (keyboard && active && active !== document.body && host.contains(active) ? active : null)
			|| focusable(event.target.closest('button, a[href], [tabindex]'))
			|| Array.from(host.querySelectorAll('button, a[href], [tabindex]')).find(element => focusable(element))
			|| trigger;
		if (keyboard || (x === 0 && y === 0)) {
			const box = on.getBoundingClientRect();
			x = box.left;
			y = box.bottom;
		}
		const pending = this._contextPending = { trigger, x, y, keyboard, back: host.contains(on) && focusable(on) ? on : null };
		// A press the menu did not open from (its button's own press swallowed it) leaves nothing behind for a later click.
		if (typeof window.setTimeout === 'function') window.setTimeout(() => { if (this._contextPending === pending) this._contextPending = null; }, 1000);
		// A hover card's preview over the element (an exit's) gives way to the menu, and stays closed until the pointer
		// comes back from outside, as after Escape (hover-card.js).
		Array.from(host.querySelectorAll('[data-hover-host]')).forEach(hover => {
			hover.__hoverDismissed = true;
			Array.from(hover.querySelectorAll('[data-hover-card]')).forEach(card => {
				try { if (card.matches(':popover-open')) card.hidePopover(); } catch (e) { /* already closed */ }
			});
		});
		const open = (this._popovers || []).find(entry => entry.button === trigger);
		if (open) {
			// Already open from this element: it moves to the pointer.
			this._contextPending = null;
			this._contextPlace(open.panel, x, y);
			if (pending.back) open.panel._contextBack = pending.back;
			if (keyboard) {
				const first = Array.from(open.panel.querySelectorAll('button:not([disabled]), a[href]'))
					.find(control => !control.hasAttribute('popovertarget'));
				if (first) first.focus();
			}
			return;
		}
		trigger.click();
	},

	// The point a right-click asked this menu to hang from, taken once, when the menu opens.
	_takeContext: function (button) {
		const pending = this._contextPending;
		if (!pending || !button || pending.trigger !== button) return null;
		this._contextPending = null;
		return pending;
	},

	// Hangs the panel from a point: an empty fixed box there is its anchor, so the panel is turned over and kept on
	// the screen as it is beside a button.
	_contextPlace: function (panel, x, y) {
		let point = this._contextPoint;
		if (!point || !point.isConnected) {
			point = this._contextPoint = document.createElement('div');
			point.className = 'kit-context-point';
			point.setAttribute('aria-hidden', 'true');
			document.body.appendChild(point);
		}
		point.style.left = Math.round(x) + 'px';
		point.style.top = Math.round(y) + 'px';
		this._placeMenu(panel, point, { anchor: 'top-left', transform: 'top-left' });
	},

	registerPaletteHotkey: function (dotnetRef) {
		this._paletteRef = dotnetRef;
		if (this._paletteListening) {
			return;
		}

		this._paletteListening = true;
		document.addEventListener('keydown', event => {
			if (event.key !== 'k' && event.key !== 'K') return;
			if (!event.ctrlKey && !event.metaKey) return;
			// AltGr+K (ctrl+alt on Windows layouts) types a character; Ctrl+Shift+K is a browser's console.
			if (event.altKey || event.shiftKey) return;
			if (!this._paletteRef) return;
			const target = event.target;
			const tag = target && target.tagName;
			// A field keeps the key, except where the player types commands (the Play composer and the terminal's
			// line): the palette is how they find one there.
			const field = tag === 'INPUT' || tag === 'TEXTAREA' || tag === 'SELECT' || (target && target.isContentEditable);
			if (field && !(target.closest && target.closest('.composer-scope, .term-input'))) return;
			event.preventDefault();
			const pending = this._paletteRef.invokeMethodAsync('OpenPaletteFromHotkey');
			if (pending && typeof pending.catch === 'function') {
				// The shell was disposed between the key and the call (a page on another layout).
				pending.catch(() => { });
			}
		});
	},

	// The shell that registered is going away (the login and setup pages use another layout).
	unregisterPaletteHotkey: function () {
		this._paletteRef = null;
	},

	// A pose's mentions are rendered HTML links to /character/{Name}. In Play a plain click opens the
	// character sheet instead; a modified or middle click keeps the link's own behaviour (a new tab).
	delegateMentions: function (element, dotnetRef) {
		if (!element || element._sharpmushMentions) return;
		const handler = event => {
			if (event.button !== 0 || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return;
			const link = event.target && event.target.closest ? event.target.closest('a.mention[data-name]') : null;
			if (!link || !element.contains(link)) return;
			event.preventDefault();
			const pending = dotnetRef.invokeMethodAsync('OpenMention', link.getAttribute('data-name'));
			if (pending && typeof pending.catch === 'function') {
				pending.catch(() => { });
			}
		};
		element._sharpmushMentions = handler;
		element.addEventListener('click', handler);
	},

	undelegateMentions: function (element) {
		if (!element || !element._sharpmushMentions) return;
		element.removeEventListener('click', element._sharpmushMentions);
		element._sharpmushMentions = null;
	},

	// Play's exits (README §5.6): pressing a keycap's letter takes that exit. Never while the reader is
	// typing (the composer, the terminal input, any field), never with a modifier or a held key, and never
	// under a dialog (the character sheet, the palette): the page behind it is not what they are using.
	// Shift counts as a modifier: a capital letter is someone typing.
	// One card holds the keys at a time, named by `owner`: in /client each character's page has its own, and only
	// the page in front registers.
	registerExitKeys: function (dotnetRef, keys, owner) {
		this._exitRef = dotnetRef;
		this._exitOwner = owner;
		this._exitKeys = new Set((keys || []).map(k => String(k).toLowerCase()));
		if (this._exitListening) return;
		this._exitListening = true;
		document.addEventListener('keydown', event => {
			if (!this._exitRef || !this._exitKeys || event.repeat) return;
			if (event.ctrlKey || event.metaKey || event.altKey || event.shiftKey) return;
			const key = typeof event.key === 'string' ? event.key.toLowerCase() : '';
			if (!this._exitKeys.has(key)) return;
			const target = event.target;
			const tag = target && target.tagName;
			// Every field keeps the key, the Play composer and the terminal's line included: there the letter is
			// part of what the player is typing.
			if (tag === 'INPUT' || tag === 'TEXTAREA' || tag === 'SELECT' || (target && target.isContentEditable)) return;
			// A dialog open over the page keeps the key; one on a page kept behind the front (inert, on /client) does not.
			const dialogs = document.querySelectorAll ? Array.from(document.querySelectorAll('[aria-modal="true"]')) : [];
			if (dialogs.some(dialog => !dialog.closest || !dialog.closest('[inert]'))) return;
			event.preventDefault();
			const pending = this._exitRef.invokeMethodAsync('GoByKey', key);
			if (pending && typeof pending.catch === 'function') {
				pending.catch(() => { });
			}
		});
	},

	// Lets go of the keys if `owner` still holds them: a page that went behind, or closed, after another page
	// took them leaves that page's keys alone. No owner lets go of them whoever holds them.
	unregisterExitKeys: function (owner) {
		if (owner !== undefined && owner !== this._exitOwner) return;
		this._exitRef = null;
		this._exitOwner = undefined;
		this._exitKeys = null;
	},

	// Play's compact screen: a phone, either way up (sideways, or the phone width shell.css uses). The room
	// banner folds into the card header there, so the terminal keeps the height. Returns whether it matches
	// now and calls OnCompactScreenChanged on the page whenever that changes (a rotation, a resize).
	compactScreenQuery: '(orientation: landscape) and (max-height: 32rem), (max-width: 760px)',

	// Play's short screen: the landscape half of compactScreenQuery, a phone held sideways. Wide enough for
	// the tablet layout and short of height for it, so Play tightens it (play--short in Play.razor.css):
	// the header on one line, the card edge to edge in focus mode. The same shape as shell.css's SHORT
	// LANDSCAPE block. Calls OnShortScreenChanged on the page whenever it changes.
	shortScreenQuery: '(orientation: landscape) and (max-height: 32rem)',

	// Any touch device (pointer: coarse) OR a narrow window (<=760px). MUST stay in sync with the
	// touch-chrome @media condition in shell.css (ResponsiveConventionsTests checks it).
	touchChromeQuery: '(max-width: 760px), (pointer: coarse)',

	// SectionShell: touch chrome now, and OnTouchChromeChanged on the component whenever a resize moves the
	// window across it. Each shell gets a watch of its own (matches, dispose), since two can be mounted at
	// once while a page changes section.
	watchTouchChrome: function (dotnetRef) {
		const query = window.matchMedia(this.touchChromeQuery);
		const handler = event => {
			const pending = dotnetRef.invokeMethodAsync('OnTouchChromeChanged', event.matches);
			if (pending && typeof pending.catch === 'function') {
				pending.catch(() => { });
			}
		};
		if (typeof query.addEventListener === 'function') {
			query.addEventListener('change', handler);
		}
		return {
			matches: () => query.matches,
			dispose: () => {
				if (typeof query.removeEventListener === 'function') {
					query.removeEventListener('change', handler);
				}
			}
		};
	},

	// How much of the layout viewport the visible one has to lose, in px, before that is the on-screen keyboard
	// rather than a browser toolbar sliding in.
	keyboardGap: 120,

	// The live scene page (SceneLive.razor). While the on-screen keyboard is up and a field on the page has focus,
	// the page pins itself to the part of the screen still visible (window.visualViewport) as
	// .scene-live-page--keyboard, with --vv-top and --vv-height: the compose sheet sits on the keyboard and the
	// header stays in view, where otherwise the browser scrolls the whole page up to the field and back down when
	// the keyboard closes. It also calls OnPageShown on the page when the tab comes back into view, so a draft
	// written on another device is read again. Returns { dispose }.
	watchSceneCompose: function (page, dotnetRef) {
		const viewport = window.visualViewport;
		const gap = this.keyboardGap;
		const isField = element => !!element && (element.tagName === 'TEXTAREA' || element.tagName === 'INPUT');
		const update = () => {
			const active = document.activeElement;
			const open = !!viewport && isField(active) && page.contains(active)
				&& window.innerHeight - viewport.height > gap;
			page.classList.toggle('scene-live-page--keyboard', open);
			if (open) {
				page.style.setProperty('--vv-top', viewport.offsetTop + 'px');
				page.style.setProperty('--vv-height', viewport.height + 'px');
			} else {
				page.style.removeProperty('--vv-top');
				page.style.removeProperty('--vv-height');
			}
		};
		// Focus leaves before it lands: judge once it has.
		const later = () => setTimeout(update, 0);
		const shown = () => {
			if (document.visibilityState !== 'visible') return;
			const pending = dotnetRef.invokeMethodAsync('OnPageShown');
			if (pending && typeof pending.catch === 'function') {
				pending.catch(() => { });
			}
		};
		if (viewport) {
			viewport.addEventListener('resize', update);
			viewport.addEventListener('scroll', update);
		}
		page.addEventListener('focusin', later);
		page.addEventListener('focusout', later);
		document.addEventListener('visibilitychange', shown);
		window.addEventListener('focus', shown);
		return {
			dispose: () => {
				if (viewport) {
					viewport.removeEventListener('resize', update);
					viewport.removeEventListener('scroll', update);
				}
				page.removeEventListener('focusin', later);
				page.removeEventListener('focusout', later);
				document.removeEventListener('visibilitychange', shown);
				window.removeEventListener('focus', shown);
				page.classList.remove('scene-live-page--keyboard');
			}
		};
	},

	watchCompactScreen: function (dotnetRef) {
		return this._watchScreen('_compactScreen', this.compactScreenQuery, dotnetRef, 'OnCompactScreenChanged');
	},

	unwatchCompactScreen: function () {
		this._unwatchScreen('_compactScreen');
	},

	watchShortScreen: function (dotnetRef) {
		return this._watchScreen('_shortScreen', this.shortScreenQuery, dotnetRef, 'OnShortScreenChanged');
	},

	unwatchShortScreen: function () {
		this._unwatchScreen('_shortScreen');
	},

	// LayoutStyleService: the layout style's data attributes on <html>, which css/layouts.css matches, and its own
	// stylesheet, which applies only while it is on. Laid after the theme's, so a layout style's rule wins.
	applyLayoutStyle: function (attributes, css) {
		for (const [name, value] of Object.entries(attributes)) {
			document.documentElement.setAttribute('data-' + name, value);
		}
		document.getElementById('sharp-layout-boot')?.remove();
		let style = document.getElementById('sharp-layout');
		if (!css) {
			style?.remove();
			return;
		}
		if (!style) {
			style = document.createElement('style');
			style.id = 'sharp-layout';
			document.head.appendChild(style);
		}
		style.textContent = css;
	},

	// Codex: "On this page", the current page's headings as links, beside the page. A heading without an id is
	// given one from its text. Rebuilt whenever the page's content changes; hidden with fewer than two headings.
	watchPageHeadings: function (list) {
		this.unwatchPageHeadings();
		const page = document.querySelector('.phosphor-page');
		if (!page || !list) return;
		const build = () => {
			const headings = [...page.querySelectorAll('h2, h3')].filter(h => h.textContent.trim() && !h.closest('.phosphor-toc, [hidden], .visually-hidden'));
			const used = new Set();
			const items = headings.map(h => {
				if (!h.id) {
					let id = 'h-' + h.textContent.trim().toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/^-|-$/g, '');
					while (used.has(id) || document.getElementById(id)) id += '-';
					h.id = id;
				}
				used.add(h.id);
				return { id: h.id, text: h.textContent.trim(), level: h.tagName === 'H3' ? 3 : 2 };
			});
			// A page that lists its own headings (the wiki's "On this page" card) keeps its own; the column stays hidden.
			list.closest('.phosphor-toc')?.toggleAttribute('hidden', items.length < 2 || !!page.querySelector('.wiki-toc'));
			const key = JSON.stringify(items);
			if (key === list.dataset.key) return;
			list.dataset.key = key;
			list.replaceChildren(...items.map(item => {
				const li = document.createElement('li');
				li.className = 'phosphor-toc-item phosphor-toc-item--' + item.level;
				const a = document.createElement('a');
				a.href = '#' + item.id;
				a.textContent = item.text;
				a.addEventListener('click', event => {
					event.preventDefault();
					document.getElementById(item.id)?.scrollIntoView({ block: 'start' });
				});
				li.appendChild(a);
				return li;
			}));

		};
		let pending = 0;
		const observer = new MutationObserver(() => {
			if (pending) return;
			pending = requestAnimationFrame(() => { pending = 0; build(); });
		});
		observer.observe(page, { childList: true, subtree: true, characterData: true });
		build();
		this._headingWatch = observer;
	},

	unwatchPageHeadings: function () {
		this._headingWatch?.disconnect();
		this._headingWatch = null;
	},

	// ThemeProvider: the theme's parts as data attributes on <html> (data-texture="galaxy", ...), which the rules in
	// css/themes/ match. A theme sets every part, so each call replaces the last one's values.
	// The theme index.html painted while the portal loaded goes: the provider's own <style> stands in its place, and a
	// rule or token only the earlier theme had would otherwise stay on the page.
	applyThemeParts: function (parts) {
		for (const [name, value] of Object.entries(parts)) {
			document.documentElement.setAttribute('data-' + name, value);
		}
		document.getElementById('sharp-theme-boot')?.remove();
	},

	// ThemeService: the game's default theme follows the browser's light or dark preference.
	watchLightScheme: function (dotnetRef) {
		return this._watchScreen('_lightScheme', '(prefers-color-scheme: light)', dotnetRef, 'OnLightSchemeChanged');
	},

	_watchScreen: function (slot, condition, dotnetRef, method) {
		this._unwatchScreen(slot);
		const query = window.matchMedia(condition);
		const handler = event => {
			const pending = dotnetRef.invokeMethodAsync(method, event.matches);
			if (pending && typeof pending.catch === 'function') {
				pending.catch(() => { });
			}
		};
		if (typeof query.addEventListener === 'function') {
			query.addEventListener('change', handler);
		}
		this[slot] = { query, handler };
		return query.matches;
	},

	_unwatchScreen: function (slot) {
		const watch = this[slot];
		this[slot] = null;
		if (watch && typeof watch.query.removeEventListener === 'function') {
			watch.query.removeEventListener('change', watch.handler);
		}
	},

	// FormattedInput: a textarea with a styled layer over it. The layer copies the textarea's box (font,
	// padding, border widths, the scrollbar's width) and follows its scroll, so each rendered character sits
	// over the transparent one it shows. Undo and redo go to the draft, which keeps the formatting the
	// textarea's own history knows nothing of; Ctrl/Cmd+B, +U and +\ are the format shortcuts.
	_formattedBoxProps: ['fontFamily', 'fontSize', 'fontWeight', 'fontStyle', 'fontStretch', 'lineHeight',
		'letterSpacing', 'wordSpacing', 'tabSize', 'textIndent', 'textTransform', 'paddingTop', 'paddingLeft',
		'paddingBottom', 'borderTopWidth', 'borderRightWidth', 'borderBottomWidth', 'borderLeftWidth',
		'borderTopStyle', 'borderRightStyle', 'borderBottomStyle', 'borderLeftStyle', 'direction'],

	formattedInput: function (textarea, dotnetRef) {
		if (!textarea || textarea._sharpmushFormatted) return;
		const state = { overlay: null, observer: null, composing: false };
		state.compositionstart = () => { state.composing = true; };
		state.compositionend = () => { state.composing = false; };
		const call = (action) => {
			const pending = dotnetRef.invokeMethodAsync('Shortcut', action, textarea.selectionStart, textarea.selectionEnd);
			if (pending && typeof pending.catch === 'function') pending.catch(() => { });
		};
		state.keydown = event => {
			if (!(event.ctrlKey || event.metaKey) || event.altKey || event.isComposing) return;
			const key = (event.key || '').toLowerCase();
			let action = null;
			if (key === 'z') action = event.shiftKey ? 'redo' : 'undo';
			else if (key === 'y' && !event.shiftKey) action = 'redo';
			else if (key === 'b' && !event.shiftKey) action = 'bold';
			else if (key === 'u' && !event.shiftKey) action = 'underline';
			else if (key === '\\') action = 'clear';
			if (!action) return;
			event.preventDefault();
			call(action);
		};
		state.beforeinput = event => {
			if (event.inputType !== 'historyUndo' && event.inputType !== 'historyRedo') return;
			event.preventDefault();
			call(event.inputType === 'historyUndo' ? 'undo' : 'redo');
		};
		state.scroll = () => this._formattedScroll(textarea);
		textarea.addEventListener('keydown', state.keydown);
		textarea.addEventListener('beforeinput', state.beforeinput);
		textarea.addEventListener('scroll', state.scroll);
		textarea.addEventListener('compositionstart', state.compositionstart);
		textarea.addEventListener('compositionend', state.compositionend);
		textarea._sharpmushFormatted = state;
	},

	// A guide may fill only an idle, empty composer. Read the DOM as well as the managed draft:
	// an input/composition event may still be queued on its way to Blazor.
	formattedInputBusy: function (textarea) {
		const state = textarea && textarea._sharpmushFormatted;
		return !state || state.composing || textarea.value.length > 0;
	},

	formattedOverlay: function (textarea, overlay) {
		const state = textarea && textarea._sharpmushFormatted;
		if (!state || !overlay) return;
		state.overlay = overlay;
		if (state.observer) state.observer.disconnect();
		if (typeof ResizeObserver === 'function') {
			state.observer = new ResizeObserver(() => this.formattedSync(textarea));
			state.observer.observe(textarea);
		}
		this.formattedSync(textarea);
	},

	formattedSync: function (textarea) {
		const state = textarea && textarea._sharpmushFormatted;
		const overlay = state && state.overlay;
		if (!overlay || !overlay.isConnected) return;
		const style = getComputedStyle(textarea);
		for (const prop of this._formattedBoxProps) overlay.style[prop] = style[prop];
		overlay.style.borderColor = 'transparent';
		// The layer is sized to the textarea's border box, whatever box-sizing the textarea itself uses.
		overlay.style.boxSizing = 'border-box';
		// The textarea's scrollbar narrows the text; the layer has none, so it pads that width instead.
		const borders = parseFloat(style.borderLeftWidth) + parseFloat(style.borderRightWidth);
		const scrollbar = Math.max(0, textarea.offsetWidth - textarea.clientWidth - borders);
		overlay.style.paddingRight = (parseFloat(style.paddingRight) + scrollbar) + 'px';
		overlay.style.left = textarea.offsetLeft + 'px';
		overlay.style.top = textarea.offsetTop + 'px';
		overlay.style.width = textarea.offsetWidth + 'px';
		overlay.style.height = textarea.offsetHeight + 'px';
		this._formattedScroll(textarea);
	},

	_formattedScroll: function (textarea) {
		const state = textarea._sharpmushFormatted;
		const overlay = state && state.overlay;
		if (!overlay || !overlay.isConnected) return;
		overlay.scrollTop = textarea.scrollTop;
		overlay.scrollLeft = textarea.scrollLeft;
	},

	unformattedInput: function (textarea) {
		const state = textarea && textarea._sharpmushFormatted;
		if (!state) return;
		textarea.removeEventListener('keydown', state.keydown);
		textarea.removeEventListener('beforeinput', state.beforeinput);
		textarea.removeEventListener('scroll', state.scroll);
		textarea.removeEventListener('compositionstart', state.compositionstart);
		textarea.removeEventListener('compositionend', state.compositionend);
		if (state.observer) state.observer.disconnect();
		textarea._sharpmushFormatted = null;
	},

	// The textarea's selection, read synchronously by FormattedInput so an input is applied before the next.
	fieldSelection: function (textarea) {
		if (!textarea || typeof textarea.selectionStart !== 'number') return null;
		return [textarea.selectionStart, textarea.selectionEnd];
	},

	fieldSelect: function (textarea, start, end) {
		if (!textarea) return;
		textarea.focus();
		textarea.setSelectionRange(start, end);
		this.formattedSync(textarea);
	},

	// Play's composer: Enter sends and Shift+Enter is a new line. Decided here, per key, because Blazor
	// decides preventDefault when it renders and would swallow the key after the one that sent. An Enter
	// that ends an IME composition belongs to the composition; Safari sends that Enter after compositionend,
	// with isComposing false, and keyCode 229 is then the only sign of it.
	// In Command mode (composer-input--command) a one-line draft's Up and Down walk the command history
	// (PlayComposer.OnKeyDownAsync), and do not also move the caret: the recalled command is in the field
	// before the browser acts on the key, and Up would put the caret at its start.
	composerEnter: function (element, dotnetRef) {
		if (!element || element._sharpmushEnter) return;
		const handler = event => {
			if ((event.key === 'ArrowUp' || event.key === 'ArrowDown') && !event.shiftKey && !event.ctrlKey
				&& !event.metaKey && !event.altKey && !event.isComposing && element.classList
				&& element.classList.contains('composer-input--command') && !(element.value || '').includes('\n')) {
				event.preventDefault();
				return;
			}
			if (event.key !== 'Enter' || event.shiftKey || event.ctrlKey || event.metaKey || event.altKey
				|| event.isComposing || event.keyCode === 229) return;
			event.preventDefault();
			const pending = dotnetRef.invokeMethodAsync('SendFromEnter');
			if (pending && typeof pending.catch === 'function') {
				pending.catch(() => { });
			}
		};
		element._sharpmushEnter = handler;
		element.addEventListener('keydown', handler);
	},

	uncomposerEnter: function (element) {
		if (!element || !element._sharpmushEnter) return;
		element.removeEventListener('keydown', element._sharpmushEnter);
		element._sharpmushEnter = null;
	},

	// Back-compat alias.
	isNarrow: function () {
		return this.isTouchChrome();
	},

	// How far a pointer must travel to grow or shrink a layout-editor widget by one grid column.
	// A run of N columns measures N tracks plus the N-1 gaps between them, so one column's worth of
	// travel is one track plus one gap — which is (content width + gap) / columns. The zone's own
	// padding is not track space, hence the subtraction.
	//
	// Returns 0 when the zone has collapsed to fewer tracks than asked for (the narrow-viewport rule
	// in LayoutEditor.razor.css drops the grid to a single column). Callers treat that as "pointer
	// resize is unavailable here" rather than dividing by a meaningless number.
	gridColumnWidth: function (zoneWrapperId, columns) {
		const zone = document.getElementById(zoneWrapperId)?.querySelector('.le-zone-drop');
		if (!zone || !columns) {
			return 0;
		}

		const style = getComputedStyle(zone);
		if (style.gridTemplateColumns.split(' ').filter(Boolean).length < columns) {
			return 0;
		}

		const gap = parseFloat(style.columnGap) || 0;
		const content = zone.clientWidth - parseFloat(style.paddingLeft) - parseFloat(style.paddingRight);
		return content > 0 ? (content + gap) / columns : 0;
	},

	// Routes the rest of a resize gesture to the grip even once the pointer has left it — which it
	// will, because the widget the grip sits on is being resized out from under it. The alternative,
	// a full-viewport overlay, cannot work here: an ancestor declares a CSS container, and a container
	// is a containing block for position:fixed, so the overlay would be clipped to the page area.
	capturePointer: function (elementId, pointerId) {
		const el = document.getElementById(elementId);
		if (!el) {
			return;
		}

		try {
			el.setPointerCapture(pointerId);
		} catch {
			// The pointer was released between the Blazor round trip and this call. Nothing to capture.
		}
	}
};
