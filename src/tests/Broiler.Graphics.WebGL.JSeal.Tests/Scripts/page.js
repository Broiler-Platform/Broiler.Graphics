// The few things of a document that canvases need, for an engine that has none. "host" has what scripts cannot do:
// getContext(canvas, type, options) and resize(canvas, width, height).
(function (host) {
  "use strict";
  var hide = function (object, name, value) { Object.defineProperty(object, name, { value: value }); return value; };

  class Event {
    constructor(type, init) {
      if (arguments.length === 0) throw new TypeError("An event needs a type.");
      var name = String(type), from = init === undefined || init === null ? {} : init;
      hide(this, "own", { type: name, bubbles: Boolean(from.bubbles), cancelable: Boolean(from.cancelable), composed: Boolean(from.composed), isCanceled: false, target: null });
    }
    get type() { return this.own.type; }
    get bubbles() { return this.own.bubbles; }
    get cancelable() { return this.own.cancelable; }
    get composed() { return this.own.composed; }
    get target() { return this.own.target; }
    get defaultPrevented() { return this.own.isCanceled; }
    preventDefault() { if (this.own.cancelable) this.own.isCanceled = true; }
  }

  class EventTarget {
    constructor() { hide(this, "listeners", []); }
    addEventListener(type, listener) { this.listeners.push({ type: String(type), listener: listener }); }
    removeEventListener(type, listener) {
      var index = this.listeners.findIndex(function (it) { return it.type === String(type) && it.listener === listener; });
      if (index >= 0) this.listeners.splice(index, 1);
    }
    dispatchEvent(event) {
      event.own.target = this;
      this.listeners.slice().forEach(function (it) { if (it.type === event.type) it.listener.call(event.target, event); });
      return !event.own.isCanceled;
    }
  }

  class HTMLCanvasElement extends EventTarget {
    constructor() { super(); hide(this, "size", { width: 300, height: 150 }); }
    get width() { return this.size.width; }
    set width(value) { this.size.width = value >>> 0; host.resize(this, this.size.width, this.size.height); }
    get height() { return this.size.height; }
    set height(value) { this.size.height = value >>> 0; host.resize(this, this.size.width, this.size.height); }
    getContext(type, options) { return host.getContext(this, String(type), options); }
  }

  class DOMException extends Error {
    constructor(message, name) { super(message); hide(this, "name", String(name)); }
  }

  [Event, EventTarget, HTMLCanvasElement, DOMException].forEach(function (it) { Object.defineProperty(globalThis, it.name, { value: it, writable: true, configurable: true }); });
})
