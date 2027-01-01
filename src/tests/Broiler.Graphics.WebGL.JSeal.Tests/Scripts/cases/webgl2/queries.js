// Queries and fences, as far as one script can see. What comes after it is in events.js.

Object.assign(cases, {
  // As long as the script runs, there is no answer (6.23).
  "queries: what a script learns about its own": function (gl) {
    var own = gl.createQuery(), T = gl.ANY_SAMPLES_PASSED, result = [gl.isQuery(own), gl.getQuery(T, gl.CURRENT_QUERY)], say = function (label) { result.push(label + ": " + error(gl)); };
    ready(gl);
    gl.beginQuery(T, own);
    result.push(gl.isQuery(own), gl.getQuery(T, gl.CURRENT_QUERY) === own, gl.getQuery(gl.ANY_SAMPLES_PASSED_CONSERVATIVE, gl.CURRENT_QUERY), gl.getQuery(gl.TRANSFORM_FEEDBACK_PRIMITIVES_WRITTEN, gl.CURRENT_QUERY));
    gl.drawArrays(gl.TRIANGLES, 0, 3);
    result.push(gl.getQueryParameter(own, gl.QUERY_RESULT_AVAILABLE));
    say("while it is active");
    gl.endQuery(T);
    gl.finish();
    result.push(gl.getQuery(T, gl.CURRENT_QUERY), gl.getQueryParameter(own, gl.QUERY_RESULT_AVAILABLE), gl.getQueryParameter(own, gl.QUERY_RESULT_AVAILABLE), error(gl));
    return result;
  },
  "queries: two at once": function (gl) {
    var list = [0, 1, 2].map(function () { return gl.createQuery(); }), result = [], say = function (label) { result.push(label + ": " + error(gl)); };
    gl.beginQuery(gl.ANY_SAMPLES_PASSED, list[0]); say("the first");
    gl.beginQuery(gl.ANY_SAMPLES_PASSED, list[1]); say("the same target");
    gl.beginQuery(gl.ANY_SAMPLES_PASSED_CONSERVATIVE, list[1]); say("nearly the same target");
    gl.beginQuery(gl.TRANSFORM_FEEDBACK_PRIMITIVES_WRITTEN, list[0]); say("the same query");
    gl.beginQuery(gl.TRANSFORM_FEEDBACK_PRIMITIVES_WRITTEN, list[2]); say("another target");
    gl.endQuery(gl.ANY_SAMPLES_PASSED_CONSERVATIVE); say("end the wrong one");
    gl.endQuery(gl.ANY_SAMPLES_PASSED); say("end");
    gl.endQuery(gl.ANY_SAMPLES_PASSED); say("end again");
    gl.beginQuery(gl.ANY_SAMPLES_PASSED_CONSERVATIVE, list[0]); say("a query that had another target");
    gl.beginQuery(gl.ANY_SAMPLES_PASSED, list[0]); say("begin again");
    gl.endQuery(gl.ANY_SAMPLES_PASSED); say("end");
    gl.endQuery(gl.TRANSFORM_FEEDBACK_PRIMITIVES_WRITTEN); say("end the other");
    return result;
  },
  "queries: targets that do not exist": function (gl) {
    var fresh = gl.createQuery(), used = gl.createQuery(), result = [];
    gl.beginQuery(gl.ANY_SAMPLES_PASSED, used);
    gl.endQuery(gl.ANY_SAMPLES_PASSED);
    gl.beginQuery(gl.SAMPLES, fresh);
    result.push(error(gl));
    gl.beginQuery(gl.SAMPLES, used);
    result.push(error(gl));
    gl.endQuery(gl.SAMPLES);
    result.push(error(gl), gl.getQuery(gl.SAMPLES, gl.CURRENT_QUERY), error(gl), gl.getQuery(gl.ANY_SAMPLES_PASSED, gl.SAMPLES), error(gl));
    return result.concat(gl.getQueryParameter(fresh, gl.QUERY_RESULT), error(gl), gl.getQueryParameter(used, gl.SAMPLES), error(gl));
  },
  // An active query that is deleted ends, and another one can begin (6.42).
  "deleteQuery: an active one": function (gl) {
    var own = gl.createQuery(), other = gl.createQuery(), T = gl.ANY_SAMPLES_PASSED, result = [];
    gl.beginQuery(T, own);
    gl.deleteQuery(own);
    result.push(gl.isQuery(own), gl.getQuery(T, gl.CURRENT_QUERY), error(gl));
    gl.endQuery(T);
    result.push(error(gl));
    gl.beginQuery(T, other);
    result.push(gl.getQuery(T, gl.CURRENT_QUERY) === other, error(gl));
    gl.getQueryParameter(own, gl.QUERY_RESULT);
    return result.concat(error(gl));
  },
  "fences: what a script learns about its own": function (gl) {
    var own = gl.fenceSync(gl.SYNC_GPU_COMMANDS_COMPLETE, 0), ask = function () { return ["OBJECT_TYPE", "SYNC_CONDITION", "SYNC_STATUS", "SYNC_FLAGS"].map(function (name) { return gl.getSyncParameter(own, gl[name]); }).join(); }, result = [gl.isSync(own), ask()];
    gl.finish();
    result.push(ask(), gl.clientWaitSync(own, 0, 0) === gl.TIMEOUT_EXPIRED, gl.clientWaitSync(own, gl.SYNC_FLUSH_COMMANDS_BIT, 0) === gl.TIMEOUT_EXPIRED, gl.getParameter(gl.MAX_CLIENT_WAIT_TIMEOUT_WEBGL), error(gl));
    gl.waitSync(own, 0, gl.TIMEOUT_IGNORED);
    result.push(error(gl));
    gl.deleteSync(own);
    return result.concat(gl.isSync(own), error(gl));
  }
});
