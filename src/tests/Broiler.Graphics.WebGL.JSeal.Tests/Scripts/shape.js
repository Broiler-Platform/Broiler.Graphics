// What a script can find out about the interfaces of WebGL. Chromium, both engines and the interface definition have to
// give the same picture.

// Describes the properties of an object: a constant, a method with its length, or an attribute with the names of its
// functions. The letters at the end say whether it can be written, enumerated and configured.
function members(of) {
  var flags = function (it) { return (it.writable ? "w" : "") + (it.enumerable ? "e" : "") + (it.configurable ? "c" : "") || "-"; };
  var result = {};
  Object.getOwnPropertyNames(of).sort().forEach(function (name) {
    var it = Object.getOwnPropertyDescriptor(of, name), value = it.value;
    var kind = it.get ? "attribute " + it.get.name + (it.set ? ", " + it.set.name + " " + it.set.length : "") : typeof value === "function" ? "method " + value.name + " " + value.length : typeof value === "object" ? "object" : String(value);
    result[name] = kind + " " + flags(it);
  });
  Object.getOwnPropertySymbols(of).forEach(function (symbol) {
    var it = Object.getOwnPropertyDescriptor(of, symbol);
    result[String(symbol)] = String(it.value) + " " + flags(it);
  });
  return result;
}

// "gl" is a context for WebGL 1, and "gl2" one for WebGL 2. Extensions that neither of them has are left out.
function shape(gl, gl2, names, extensions) {
  var result = { interfaces: {}, extensions: {} };
  names.forEach(function (name) {
    var it = globalThis[name], here = Object.getOwnPropertyDescriptor(globalThis, name), parent = Object.getPrototypeOf(it);
    result.interfaces[name] = {
      global: (here.writable ? "w" : "") + (here.enumerable ? "e" : "") + (here.configurable ? "c" : ""),
      parent: parent === Function.prototype ? null : parent.name,
      parentOfPrototype: Object.getPrototypeOf(it.prototype) === (parent === Function.prototype ? Object.prototype : parent.prototype),
      object: members(it), prototype: members(it.prototype),
    };
  });
  extensions.forEach(function (name) {
    var it = gl.getExtension(name) || gl2.getExtension(name), prototype = it && Object.getPrototypeOf(it);
    if (it) result.extensions[name] = { parentOfPrototype: Object.getPrototypeOf(prototype) === Object.prototype, prototype: members(prototype) };
  });
  var array = gl.getExtension("OES_vertex_array_object").createVertexArrayOES(), prototype = Object.getPrototypeOf(array);
  result.extensions.WebGLVertexArrayObjectOES = { parentOfPrototype: Object.getPrototypeOf(prototype) === WebGLObject.prototype, prototype: members(prototype) };
  return JSON.stringify(result);
}
