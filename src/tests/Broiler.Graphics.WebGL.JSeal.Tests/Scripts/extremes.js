// Extreme numbers in place of every number that an operation gets, alone and in pairs. What comes of it is an error of WebGL or
// nothing at all. It is never an exception, and the graphics driver must not notice. The calls are those of conversions.js.

var ALONE = [-9007199254740991, -4294967296, -2147483648, -2147483647, -65536, -3, -1, 0, 1, 2, 3, 4, 7, 8, 16, 255, 65536, 536870911, 536870912, 536870913, 1073741823, 1073741824, 1073741825,
  2147483647, 2147483648, 4294967295, 4294967296, 4294967300, 8589934592, 9007199254740991];
var PAIRS = [-2147483648, -1, 0, 1, 4, 536870913, 1073741824, 2147483647, 4294967295, 4294967300];

// To draw something a billion times is no mistake. It only takes long.
function takesLong(label, index, number) { return /(drawArraysInstanced|drawElementsInstanced)/.test(label) && index === (/Arrays/.test(label) ? 3 : 4) && (number | 0) > 4; }

// Gives attempt(changes), which calls an operation with some other arguments and answers with the code of the error.
function prepareCall(gl, label) {
  var names = label.split(" ")[0].split("."), it = prepare(gl), on = gl, name = names[names.length - 1];
  gl.getExtension("WEBGL_compressed_texture_s3tc");
  if (names.length > 1) on = it.ext = gl.getExtension(names[0]);
  var good = GOOD[label](it);
  gl.getError();
  return {
    places: good.map(function (_, i) { return i; }).filter(function (i) { return typeof good[i] === "number"; }),
    attempt: function (changes) {
      var given = good.slice();
      for (var place in changes) {
        if (takesLong(label, +place, changes[place])) return "-";
        given[place] = changes[place];
      }
      on[name].apply(on, given);
      return gl.getError();
    }
  };
}

// The codes of all errors, one for each call. The last one in each list is that of the call as it should be.
function extremes(gl, label) {
  var call = prepareCall(gl, label), result = {};
  call.places.forEach(function (first, i) {
    result[first] = ALONE.map(function (a) { var changes = {}; changes[first] = a; return call.attempt(changes); }).concat(call.attempt({}));
    call.places.slice(i + 1).forEach(function (second) {
      var list = result[first + " and " + second] = [];
      PAIRS.forEach(function (a) { PAIRS.forEach(function (b) { var changes = {}; changes[first] = a; changes[second] = b; list.push(call.attempt(changes)); }); });
      list.push(call.attempt({}));
    });
  });
  return result;
}

// The same for what pixelStorei can say in WebGL 2. Its numbers are multiplied with each other, so this tries all of them together.
var STORES = ["ROW_LENGTH", "SKIP_PIXELS", "SKIP_ROWS", "IMAGE_HEIGHT", "SKIP_IMAGES"], LENGTHS = [0, 0, 1, 2, 65536, 536870912, 536870913, 1073741824, 2147483647];
function extremeStores(gl, label, count) {
  var call = prepareCall(gl, label), seed = 7, errors = {};
  var below = function (n) { seed = (seed * 16807) % 2147483647; return seed % n; };
  for (var i = 0; i < count; i++) {
    STORES.forEach(function (name) { ["UNPACK_", "PACK_"].forEach(function (way) { if (way + name in gl) gl.pixelStorei(gl[way + name], LENGTHS[below(LENGTHS.length)]); }); });
    ["UNPACK_ALIGNMENT", "PACK_ALIGNMENT"].forEach(function (name) { gl.pixelStorei(gl[name], 1 << below(4)); });
    var code = call.attempt({});
    errors[code] = (errors[code] || 0) + 1;
  }
  return errors;
}

// The operations of WEBGL_multi_draw take their numbers in lists, and each list has an offset.
function extremeLists(gl) {
  prepare(gl);
  var ext = gl.getExtension("WEBGL_multi_draw"), errors = {}, T = gl.TRIANGLES, S = gl.UNSIGNED_SHORT, numbers = PAIRS.concat(65536, 536870912), few = function (it) { return Math.min(it, 4); };
  var attempt = function () { var code = gl.getError(); errors[code] = (errors[code] || 0) + 1; }, list = function (a, b) { return new Int32Array([a, b]); };
  gl.getError();
  numbers.forEach(function (a) {
    numbers.forEach(function (b) {
      ext.multiDrawArraysWEBGL(T, list(0, a), 0, list(3, b), 0, 2); attempt();
      ext.multiDrawArraysInstancedWEBGL(T, list(0, a), 0, list(3, 3), 0, list(1, few(b)), 0, 2); attempt();
      ext.multiDrawElementsWEBGL(T, list(3, a), 0, S, list(0, b), 0, 2); attempt();
      ext.multiDrawElementsInstancedWEBGL(T, list(3, 3), 0, S, list(0, a), 0, list(1, few(b)), 0, 2); attempt();
      ext.multiDrawArraysWEBGL(T, list(0, 0), a, list(3, 3), b, 1); attempt();
      ext.multiDrawElementsWEBGL(T, list(3, 3), a, S, list(0, 0), b, 1); attempt();
      ext.multiDrawArraysWEBGL(T, list(0, 0), a, list(3, 3), 0, b); attempt();
      ext.multiDrawElementsInstancedWEBGL(T, list(3, 3), 0, S, list(0, 0), 0, list(1, 1), a, b); attempt();
    });
  });
  return errors;
}

// What the test in C# calls: the labels of all calls, and then the numbers of errors for each.
function extremeLabels() { return JSON.stringify(Object.keys(GOOD)); }
function tryExtremes(label) {
  var codes = {}, all = extremes(newContext(), label);
  for (var list in all) all[list].forEach(function (code) { codes[code] = (codes[code] || 0) + 1; });
  return JSON.stringify(codes);
}
function tryStores(label) { return JSON.stringify(extremeStores(newContext(), label, 2000)); }
function tryLists() { return JSON.stringify(extremeLists(newContext())); }
