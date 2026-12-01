// Named so a @worker() actor can start a Web Worker from this function's own source.
(function maldaJsRuntime(global) {
  "use strict";

  function coerceToInt(value) {
    if (value === null || value === undefined) return 0;
    if (typeof value === "number") return Number.isFinite(value) ? Math.trunc(value) : 0;
    if (typeof value === "boolean") return value ? 1 : 0;
    // Only an optionally signed decimal integer in the int range parses (int.TryParse on
    // the interpreter and C#); "3.5", "1e3", "0x10" and "abc" give 0.
    if (typeof value === "string") {
      const text = value.trim();
      if (!/^[+-]?\d+$/.test(text)) return 0;
      const parsed = Number(text);
      return parsed >= -2147483648 && parsed <= 2147483647 ? parsed : 0;
    }
    return 0;
  }

  // int(x): the interpreter's builtin, not the internal coerceToInt sink. A finite number
  // truncates toward zero and rejects a value outside the 32-bit range; a string that is not
  // a decimal integer gives 0; a bool, null, or anything else throws.
  function intBuiltin(value) {
    if (arguments.length !== 1) {
      throw new Error("int() expects 1 argument");
    }
    if (typeof value === "number") {
      // Unchecked (int) cast: out of range and non-finite values become int.MinValue.
      if (!Number.isFinite(value) || value <= -2147483649 || value >= 2147483648) {
        return -2147483648;
      }
      return Math.trunc(value);
    }
    if (typeof value === "string") {
      const text = value.trim();
      if (!/^[+-]?\d+$/.test(text)) return 0;
      const parsed = Number(text);
      return parsed >= -2147483648 && parsed <= 2147483647 ? parsed : 0;
    }
    throw new Error("Cannot convert to int");
  }

  // Infinity and NaN are real floats (as in the interpreter/C#): pass them through instead of
  // zeroing them, since every transpiled arithmetic operator goes through this helper.
  function coerceToFloat(value) {
    if (value === null || value === undefined) return 0;
    if (typeof value === "number") return value;
    if (typeof value === "boolean") return value ? 1 : 0;
    if (typeof value === "string") {
      const text = value.trim();
      if (text === "NaN") return NaN;
      const parsed = Number(text);
      return Number.isNaN(parsed) ? 0 : parsed;
    }
    return 0;
  }

  function coerceToString(value) {
    if (value === null || value === undefined) return "";
    if (typeof value === "string") return value;
    return formatValue(value);
  }

  // The text the interpreter prints for a value (RuntimeValue.ToString): print, string(),
  // $"{…}" and string + value all go through this, so every backend shows the same thing.
  // Kept tiny so V8 inlines the common string case into hot string-building loops.
  function formatValue(value) {
    return typeof value === "string" ? value : formatNonString(value);
  }

  function formatNonString(value) {
    if (value === null || value === undefined) return "null";
    switch (typeof value) {
      case "boolean": return value ? "true" : "false";
      case "number": return formatNumber(value);
      case "function": return "<function>";
    }
    if (Array.isArray(value)) return "[" + value.map(formatValue).join(", ") + "]";
    if (isBuffer(value)) return "[" + Array.from(value, formatValue).join(", ") + "]";
    if (isVariant(value)) return value.tag + "(" + variantPayload(value).map(formatValue).join(", ") + ")";
    if (typeof value.then === "function") return "<task>";
    const proto = Object.getPrototypeOf(value);
    if (proto === null || proto === Object.prototype) return "<json object>";
    if (proto.constructor && proto.constructor.name) return "<" + proto.constructor.name + " instance>";
    return String(value);
  }

  // .NET double.ToString(): shortest round-trip digits (same as JS), scientific when the
  // exponent is below -4 or at least 17, written 1E-05 / 1.5E+20. -0 prints as 0: JS cannot
  // tell an int result such as -4 % 2 (0 on the interpreter) from a float -0.0.
  function formatNumber(value) {
    const magnitude = Math.abs(value);
    if (magnitude === 0 || (magnitude >= 1e-4 && magnitude < 1e17) || !Number.isFinite(value)) {
      return String(value === 0 ? 0 : value);
    }
    const exponential = value.toExponential();
    const at = exponential.indexOf("e");
    const exponent = Number(exponential.slice(at + 1));
    const digits = String(Math.abs(exponent)).padStart(2, "0");
    return exponential.slice(0, at) + "E" + (exponent < 0 ? "-" : "+") + digits;
  }

  // MALDA +: numbers add, anything next to a string concatenates using formatValue.
  function add(left, right) {
    const leftType = typeof left;
    if (leftType === typeof right && (leftType === "number" || leftType === "string")) return left + right;
    return addMixed(left, right);
  }

  function addMixed(left, right) {
    if (typeof left === "string" || typeof right === "string") return formatValue(left) + formatValue(right);
    return left + right;
  }

  function resolveAssetUrl(url) {
    const source = coerceToString(url);
    if (!source) {
      return source;
    }
    if (
      source.indexOf("data:") === 0 ||
      source.indexOf("blob:") === 0 ||
      source.indexOf("http://") === 0 ||
      source.indexOf("https://") === 0 ||
      source.indexOf("file:") === 0 ||
      source.charAt(0) === "/"
    ) {
      return source;
    }
    const base = coerceToString(global.__maldaAssetBase);
    if (!base) {
      return source;
    }
    return base.charAt(base.length - 1) === "/" ? base + source : base + "/" + source;
  }

  function isTruthy(value) {
    // Spec §6: only null and false are falsy. 0, NaN, "", and empty arrays are truthy.
    if (value === null || value === undefined) return false;
    if (typeof value === "boolean") return value;
    return true;
  }

  function equals(left, right) {
    if (left === right) return true;
    if ((left === null || left === undefined) && (right === null || right === undefined)) return true;
    return false;
  }

  let randomState = 123456789;

  function nextRandomUnit() {
    randomState = (Math.imul(randomState, 1664525) + 1013904223) >>> 0;
    return randomState / 4294967296;
  }

  function randomBuiltin() {
    return nextRandomUnit();
  }

  function randomIntBuiltin(minValue, maxValue) {
    const min = coerceToInt(minValue);
    const max = coerceToInt(maxValue);
    if (min > max) {
      throw new Error("randomInt() min must be <= max");
    }
    const range = (max - min) + 1;
    return min + Math.floor(nextRandomUnit() * range);
  }

  function randomFloatBuiltin(minValue, maxValue) {
    const min = coerceToFloat(minValue);
    const max = coerceToFloat(maxValue);
    if (min > max) {
      throw new Error("randomFloat() min must be <= max");
    }
    return min + ((max - min) * nextRandomUnit());
  }

  function lengthBuiltin(value) {
    if (value === null || value === undefined) return 0;
    if (typeof value === "string" || Array.isArray(value) || isBuffer(value)) return value.length;
    if (typeof value === "object") return Object.keys(value).length;
    return coerceToString(value).length;
  }

  function substringBuiltin(value, start, count) {
    const text = coerceToString(value);
    const from = Math.max(0, coerceToInt(start));
    if (count === null || count === undefined) {
      return text.substring(from);
    }

    return text.substring(from, from + Math.max(0, coerceToInt(count)));
  }

  function indexOfBuiltin(value, search) {
    return coerceToString(value).indexOf(coerceToString(search));
  }

  function replaceBuiltin(value, search, replacement) {
    const oldText = coerceToString(search);
    if (oldText.length === 0) {
      throw new Error("replace() search text cannot be empty");
    }
    return coerceToString(value).split(oldText).join(coerceToString(replacement));
  }

  function lowerBuiltin(value) {
    return mapCaseSimple(coerceToString(value), false);
  }

  function roundBuiltin(value, digits) {
    const precision = digits === null || digits === undefined ? 0 : coerceToInt(digits);
    const factor = Math.pow(10, precision);
    return roundHalfToEven(coerceToFloat(value) * factor) / factor;
  }

  // Banker's rounding, like .NET Math.Round: Math.round sends -1.5 to -1 and 2.5 to 3.
  function roundHalfToEven(value) {
    if (Math.abs(value % 1) === 0.5) return 2 * Math.round(value / 2);
    return Math.round(value);
  }

  function variant(tag, payload) {
    return {
      __maldaVariant: true,
      tag: coerceToString(tag),
      payload: Array.isArray(payload) ? payload.slice() : []
    };
  }

  function isVariant(value) {
    return !!(value && typeof value === "object" && value.__maldaVariant === true);
  }

  function variantTag(value) {
    if (!isVariant(value)) return null;
    return coerceToString(value.tag);
  }

  function variantPayload(value) {
    if (!isVariant(value)) return [];
    return Array.isArray(value.payload) ? value.payload.slice() : [];
  }

  const legacyTypeTags = {
    integer: "int",
    boolean: "bool",
    dictionary: "dict"
  };

  function normalizeTypeTag(tag) {
    const trimmed = coerceToString(tag).trim();
    if (!trimmed) return "";
    return legacyTypeTags[trimmed] || trimmed;
  }

  function isMaldaDict(value) {
    return !!(value && typeof value === "object" && value.__maldaDict === true);
  }

  function markDict(value) {
    if (value && typeof value === "object" && !Array.isArray(value) && !isVariant(value)) {
      Object.defineProperty(value, "__maldaDict", {
        value: true,
        enumerable: false,
        configurable: true
      });
    }
    return value;
  }

  function typeOfBuiltin(value) {
    if (value === null || value === undefined) return "null";
    if (typeof value === "boolean") return "bool";
    if (typeof value === "string") return "string";
    if (typeof value === "number") {
      return Number.isInteger(value) ? "int" : "float";
    }
    if (isVariant(value)) return "variant";
    if (value && typeof value.then === "function") return "task";
    if (Array.isArray(value)) return "array";
    if (isBuffer(value)) return "buffer";
    if (typeof value === "object") {
      return isMaldaDict(value) ? "dict" : "object";
    }
    if (typeof value === "function") return "function";
    return "unknown";
  }

  function isTagBuiltin(value, tag) {
    const actual = typeOfBuiltin(value);
    const expected = normalizeTypeTag(tag);
    return actual === expected;
  }

  function isNumberBuiltin(value) {
    return typeof value === "number" && Number.isFinite(value);
  }

  async function allBuiltin(...args) {
    let tasks;
    if (args.length === 1 && Array.isArray(args[0])) {
      tasks = args[0];
    } else {
      tasks = args;
    }

    // Same contract as the interpreter and C# (RM 24.4.2): wait for every branch and
    // never reject; a failed branch becomes an AgentError Upstream(0, message) slot.
    const settled = await Promise.allSettled(tasks.map((task) => Promise.resolve(task)));
    return settled.map((outcome) => outcome.status === "fulfilled"
      ? outcome.value
      : variant("Upstream", [0, coerceToString(unwrapMaldaException(outcome.reason))]));
  }

  function errorBuiltin(...args) {
    if (args.length !== 1) {
      throw new Error("error() expects 1 argument: (message)");
    }
    if (typeof args[0] !== "string") {
      throw new Error("error() message must be a string");
    }
    throw new Error(args[0]);
  }

  const deferStacks = [];

  function pushDeferFrame() {
    deferStacks.push([]);
  }

  function registerDefer(action) {
    if (deferStacks.length === 0) {
      throw new Error("'defer' is only valid inside a block, function, or 'using' body.");
    }
    deferStacks[deferStacks.length - 1].push(action);
  }

  async function runAndPopDeferFrame() {
    if (deferStacks.length === 0) {
      return;
    }
    const actions = deferStacks.pop();
    for (let i = actions.length - 1; i >= 0; i--) {
      try {
        await actions[i]();
      } catch (error) {
        // Defer cleanup errors should not mask primary control flow.
      }
    }
  }

  async function disposeResource(value) {
    if (value === null || value === undefined) {
      return;
    }
    const target = value;
    for (const methodName of ["dispose", "close", "disconnect"]) {
      const method = target[methodName];
      if (typeof method === "function") {
        await method.call(target);
        return;
      }
    }
  }

  function getArray(value) {
    if (Array.isArray(value)) {
      return value.slice();
    }
    return [];
  }

  function requireReceiverArray(value, methodName) {
    if (!Array.isArray(value)) {
      throw new Error(methodName + "() expects an array");
    }
    return value;
  }

  function requireCallArity(methodName, callArgs, min, max, signature) {
    if (callArgs.length < min || callArgs.length > max) {
      if (min === max && min === 0) {
        throw new Error(methodName + "() expects 0 arguments");
      }
      if (min === max) {
        throw new Error(methodName + "() expects " + min + " argument" + (min === 1 ? "" : "s") + (signature ? ": (" + signature + ")" : ""));
      }
      throw new Error(methodName + "() expects " + min + " or " + max + " arguments");
    }
  }

  function requireCallback(methodName, value) {
    if (typeof value !== "function") {
      throw new Error(methodName + "() expects a function argument");
    }
    return value;
  }

  function normalizeArrayIndex(index, length) {
    let resolved = coerceToInt(index);
    if (resolved < 0) {
      resolved = length + resolved;
    }
    return resolved;
  }

  function rangeBuiltin(...args) {
    let start = 0;
    let end = 0;
    let step = 1;
    if (args.length === 1) {
      end = coerceToInt(args[0]);
    } else if (args.length === 2) {
      start = coerceToInt(args[0]);
      end = coerceToInt(args[1]);
    } else if (args.length === 3) {
      start = coerceToInt(args[0]);
      end = coerceToInt(args[1]);
      step = coerceToInt(args[2]);
      if (step === 0) {
        throw new Error("range() step cannot be zero");
      }
    } else {
      throw new Error("range() expects 1-3 arguments");
    }

    const result = [];
    if (step > 0) {
      for (let i = start; i < end; i += step) {
        result.push(i);
      }
    } else {
      for (let i = start; i > end; i += step) {
        result.push(i);
      }
    }
    return result;
  }

  // Interpreter join: items print as they do in print (null is "null"); a separator that
  // is not a string means ",".
  function joinBuiltin(arrayValue, separator) {
    const array = getArray(arrayValue);
    const sep = typeof separator === "string" ? separator : ",";
    return array.map((item) => formatValue(item)).join(sep);
  }

  // Interpreter sort: two numbers compare numerically, anything else by printed text with
  // the culture-aware comparison (.NET string.CompareTo, here localeCompare).
  function compareSortValues(a, b) {
    if (typeof a === "number" && typeof b === "number") {
      return a < b ? -1 : (a > b ? 1 : 0);
    }
    return formatValue(a).localeCompare(formatValue(b));
  }

  // A compare function may return a number (truncated), a bool (true = 1, false = -1) or
  // anything else (truthy = 1, falsy = -1).
  function sortBuiltin(arrayValue, compareFn) {
    const array = getArray(arrayValue);
    if (typeof compareFn === "function") {
      return array.slice().sort((a, b) => {
        const result = compareFn(a, b);
        if (typeof result === "number") {
          return Number.isFinite(result) ? Math.trunc(result) : 0;
        }
        if (typeof result === "boolean") {
          return result ? 1 : -1;
        }
        return isTruthy(result) ? 1 : -1;
      });
    }
    return array.slice().sort(compareSortValues);
  }

  // An object/dict literal entry (or a class method) named like a built-in member method
  // wins over it, as in the interpreter (JsonObject.Get looks up entries first):
  // `{ pop: () => 1 }.pop()` calls the entry. A non-function entry cannot be called.
  const noMemberEntry = Symbol("noMemberEntry");
  function callMemberEntry(receiver, methodName, callArgs) {
    if (receiver === null || typeof receiver !== "object" || Array.isArray(receiver) ||
        isVariant(receiver) || !(methodName in receiver)) {
      return noMemberEntry;
    }
    const member = receiver[methodName];
    if (typeof member !== "function") {
      throw new Error("Can only call functions, prompts, and classes.");
    }
    return member.apply(receiver, callArgs);
  }

  function isDictReceiver(value) {
    return value !== null && typeof value === "object" && !Array.isArray(value) && !isVariant(value);
  }

  // Dictionary methods (`d.keys()`, ...) on the plain objects that dict literals become.
  // A receiver that defines the method itself (class instance, Map wrapper) keeps it.
  function callDictMethod(receiver, methodName, args) {
    if (isBuffer(receiver)) throw bufNoMember();
    const callArgs = Array.isArray(args) ? args : [];
    const entryResult = callMemberEntry(receiver, methodName, callArgs);
    if (entryResult !== noMemberEntry) {
      return entryResult;
    }
    if (receiver !== null && receiver !== undefined && typeof receiver[methodName] === "function") {
      return receiver[methodName](...callArgs);
    }
    if (receiver === null || typeof receiver !== "object" || Array.isArray(receiver)) {
      throw new Error(`${methodName}() expects a dictionary receiver`);
    }
    const isEntryKey = (key) => key !== "__maldaDict";
    const requireKey = () => {
      if (typeof callArgs[0] !== "string") {
        throw new Error("Dictionary keys must be strings.");
      }
      return callArgs[0];
    };
    switch (methodName) {
      case "get": {
        requireCallArity("get", callArgs, 1, 1);
        const key = requireKey();
        return isEntryKey(key) && Object.prototype.hasOwnProperty.call(receiver, key) ? receiver[key] : null;
      }
      case "set": {
        requireCallArity("set", callArgs, 2, 2);
        receiver[requireKey()] = callArgs[1];
        return receiver;
      }
      case "remove": {
        requireCallArity("remove", callArgs, 1, 1);
        const key = requireKey();
        if (!isEntryKey(key) || !Object.prototype.hasOwnProperty.call(receiver, key)) {
          return false;
        }
        delete receiver[key];
        return true;
      }
      case "entries":
        requireCallArity("entries", callArgs, 0, 0);
        return Object.keys(receiver).filter(isEntryKey).map((key) => [key, receiver[key]]);
      case "keys":
        requireCallArity("keys", callArgs, 0, 0);
        return Object.keys(receiver).filter(isEntryKey);
      case "values":
        requireCallArity("values", callArgs, 0, 0);
        return Object.keys(receiver).filter(isEntryKey).map((key) => receiver[key]);
      case "containsKey": {
        requireCallArity("containsKey", callArgs, 1, 1);
        if (typeof callArgs[0] !== "string") {
          throw new Error("Dictionary keys must be strings.");
        }
        return isEntryKey(callArgs[0]) && Object.prototype.hasOwnProperty.call(receiver, callArgs[0]);
      }
      default:
        throw new Error(`Dictionary has no method '${methodName}'.`);
    }
  }

  function callArrayMethod(arrayValue, methodName, args) {
    if (isBuffer(arrayValue)) throw bufNoMember();
    const callArgs = Array.isArray(args) ? args : [];
    const entryResult = callMemberEntry(arrayValue, methodName, callArgs);
    if (entryResult !== noMemberEntry) {
      return entryResult;
    }
    if (methodName === "get" && isDictReceiver(arrayValue)) {
      return callDictMethod(arrayValue, methodName, callArgs);
    }
    switch (methodName) {
      case "pop": {
        requireCallArity("pop", callArgs, 0, 0);
        const array = requireReceiverArray(arrayValue, "pop");
        if (array.length === 0) {
          throw new Error("Cannot pop from empty array");
        }
        return array.pop();
      }
      case "shift": {
        requireCallArity("shift", callArgs, 0, 0);
        const array = requireReceiverArray(arrayValue, "shift");
        if (array.length === 0) {
          throw new Error("Cannot shift from empty array");
        }
        return array.shift();
      }
      case "concat": {
        requireCallArity("concat", callArgs, 1, 1);
        const array = requireReceiverArray(arrayValue, "concat");
        if (!Array.isArray(callArgs[0])) {
          throw new Error("concat() expects an array argument");
        }
        return array.concat(callArgs[0]);
      }
      case "popOrNull": {
        requireCallArity("popOrNull", callArgs, 0, 0);
        const array = requireReceiverArray(arrayValue, "popOrNull");
        return array.length === 0 ? null : array.pop();
      }
      case "shiftOrNull": {
        requireCallArity("shiftOrNull", callArgs, 0, 0);
        const array = requireReceiverArray(arrayValue, "shiftOrNull");
        return array.length === 0 ? null : array.shift();
      }
      case "get": {
        requireCallArity("get", callArgs, 1, 2);
        const array = requireReceiverArray(arrayValue, "get");
        const index = normalizeArrayIndex(callArgs[0], array.length);
        if (index < 0 || index >= array.length) {
          return callArgs.length === 2 ? callArgs[1] : null;
        }
        return array[index];
      }
      case "at": {
        requireCallArity("at", callArgs, 1, 1);
        const array = requireReceiverArray(arrayValue, "at");
        const index = normalizeArrayIndex(callArgs[0], array.length);
        if (index < 0 || index >= array.length) {
          return null;
        }
        return array[index];
      }
      case "reverse": {
        requireCallArity("reverse", callArgs, 0, 0);
        const array = requireReceiverArray(arrayValue, "reverse");
        array.reverse();
        return array;
      }
      case "slice": {
        requireCallArity("slice", callArgs, 1, 2);
        const array = requireReceiverArray(arrayValue, "slice");
        return callArgs.length === 1
          ? array.slice(coerceToInt(callArgs[0]))
          : array.slice(coerceToInt(callArgs[0]), coerceToInt(callArgs[1]));
      }
      case "indexOf": {
        requireCallArity("indexOf", callArgs, 1, 1);
        const array = requireReceiverArray(arrayValue, "indexOf");
        for (let i = 0; i < array.length; i++) {
          if (equals(array[i], callArgs[0])) {
            return i;
          }
        }
        return -1;
      }
      case "includes": {
        requireCallArity("includes", callArgs, 1, 1);
        const array = requireReceiverArray(arrayValue, "includes");
        for (let i = 0; i < array.length; i++) {
          if (equals(array[i], callArgs[0])) {
            return true;
          }
        }
        return false;
      }
      case "map": {
        requireCallArity("map", callArgs, 1, 1);
        const array = requireReceiverArray(arrayValue, "map");
        const mapper = requireCallback("map", callArgs[0]);
        return array.map((item) => mapper(item));
      }
      case "filter": {
        requireCallArity("filter", callArgs, 1, 1);
        const array = requireReceiverArray(arrayValue, "filter");
        const predicate = requireCallback("filter", callArgs[0]);
        return array.filter((item) => isTruthy(predicate(item)));
      }
      case "reduce": {
        requireCallArity("reduce", callArgs, 1, 2);
        const array = requireReceiverArray(arrayValue, "reduce");
        const reducer = requireCallback("reduce", callArgs[0]);
        if (callArgs.length === 1) {
          if (array.length === 0) {
            throw new Error("reduce() on empty array requires initial value");
          }
          return array.reduce((acc, item) => reducer(acc, item));
        }
        return array.reduce((acc, item) => reducer(acc, item), callArgs[1]);
      }
      case "forEach": {
        requireCallArity("forEach", callArgs, 1, 1);
        const array = requireReceiverArray(arrayValue, "forEach");
        const visitor = requireCallback("forEach", callArgs[0]);
        for (let i = 0; i < array.length; i++) {
          visitor(array[i]);
        }
        return null;
      }
      case "find": {
        requireCallArity("find", callArgs, 1, 1);
        const array = requireReceiverArray(arrayValue, "find");
        const predicate = requireCallback("find", callArgs[0]);
        for (let i = 0; i < array.length; i++) {
          if (isTruthy(predicate(array[i]))) {
            return array[i];
          }
        }
        return null;
      }
      case "findIndex": {
        requireCallArity("findIndex", callArgs, 1, 1);
        const array = requireReceiverArray(arrayValue, "findIndex");
        const predicate = requireCallback("findIndex", callArgs[0]);
        for (let i = 0; i < array.length; i++) {
          if (isTruthy(predicate(array[i]))) {
            return i;
          }
        }
        return -1;
      }
      case "some": {
        requireCallArity("some", callArgs, 1, 1);
        const array = requireReceiverArray(arrayValue, "some");
        const predicate = requireCallback("some", callArgs[0]);
        for (let i = 0; i < array.length; i++) {
          if (isTruthy(predicate(array[i]))) {
            return true;
          }
        }
        return false;
      }
      case "every": {
        requireCallArity("every", callArgs, 1, 1);
        const array = requireReceiverArray(arrayValue, "every");
        const predicate = requireCallback("every", callArgs[0]);
        for (let i = 0; i < array.length; i++) {
          if (!isTruthy(predicate(array[i]))) {
            return false;
          }
        }
        return true;
      }
      case "sum":
        requireCallArity("sum", callArgs, 0, 0);
        return mathSum(requireReceiverArray(arrayValue, "sum"));
      case "average":
        requireCallArity("average", callArgs, 0, 0);
        return mathAverage(requireReceiverArray(arrayValue, "average"));
      case "min":
        requireCallArity("min", callArgs, 0, 0);
        return mathMin(requireReceiverArray(arrayValue, "min"));
      case "max":
        requireCallArity("max", callArgs, 0, 0);
        return mathMax(requireReceiverArray(arrayValue, "max"));
      case "sort":
        return sortBuiltin(getArray(arrayValue), callArgs[0]);
      case "join":
        return joinBuiltin(getArray(arrayValue), callArgs[0]);
      case "except": {
        if (callArgs.length !== 1) {
          throw new Error("except() expects 1 argument");
        }
        if (!Array.isArray(callArgs[0])) {
          throw new Error("except() expects an array argument");
        }
        const array = getArray(arrayValue);
        const other = callArgs[0];
        return array.filter((item) => !other.some((candidate) => equals(item, candidate)));
      }
      default:
        throw new Error("Array method not supported in JS runtime: " + methodName);
    }
  }

  function mapVariant(value, mapper, successTag, failureTag) {
    if (!isVariant(value)) {
      throw new Error("Expected a variant value (Ok/Err/Some/None)");
    }
    if (value.tag === failureTag) {
      return value;
    }
    if (value.tag !== successTag) {
      throw new Error("map() expected variant tag '" + successTag + "' or '" + failureTag + "', got '" + value.tag + "'");
    }
    const payload = variantPayload(value);
    const mapped = mapper(payload.length > 0 ? payload[0] : null);
    return variant(successTag, [mapped]);
  }

  function describeAndThenGot(value) {
    if (isVariant(value)) {
      return "'" + coerceToString(value.tag) + "'";
    }
    return typeOfBuiltin(value);
  }

  function andThenVariant(value, mapper, successTag, failureTag, moduleName) {
    if (!isVariant(value)) {
      throw new Error("Expected a variant value (Ok/Err/Some/None)");
    }
    if (value.tag === failureTag) {
      return value;
    }
    if (value.tag !== successTag) {
      throw new Error("andThen() expected variant tag '" + successTag + "' or '" + failureTag + "', got '" + value.tag + "'");
    }
    const payload = variantPayload(value);
    const bound = mapper(payload.length > 0 ? payload[0] : null);
    if (!isVariant(bound) || (bound.tag !== successTag && bound.tag !== failureTag)) {
      throw new Error(
        "andThen() expected fn to return " + successTag + "/" + failureTag +
        "; got " + describeAndThenGot(bound) + ". Use " + moduleName + ".map to transform a payload."
      );
    }
    return bound;
  }

  function unwrapOrVariant(value, defaultValue, successTag) {
    if (!isVariant(value)) {
      throw new Error("Expected a variant value (Ok/Err/Some/None)");
    }
    const payload = variantPayload(value);
    if (value.tag === successTag && payload.length > 0) {
      return payload[0];
    }
    return defaultValue;
  }

  function isVariantTag(value, tag) {
    return isVariant(value) && coerceToString(value.tag) === tag;
  }

  const resultStdLib = {
    ok(value) {
      return variant("Ok", [value]);
    },
    err(value) {
      return variant("Err", [value]);
    },
    map(value, mapper) {
      return mapVariant(value, mapper, "Ok", "Err");
    },
    andThen(value, mapper) {
      return andThenVariant(value, mapper, "Ok", "Err", "result");
    },
    unwrapOr(value, defaultValue) {
      return unwrapOrVariant(value, defaultValue, "Ok");
    },
    isOk(value) {
      return isVariantTag(value, "Ok");
    },
    isErr(value) {
      return isVariantTag(value, "Err");
    }
  };

  const optionStdLib = {
    some(value) {
      return variant("Some", [value]);
    },
    none() {
      return variant("None", []);
    },
    map(value, mapper) {
      return mapVariant(value, mapper, "Some", "None");
    },
    andThen(value, mapper) {
      return andThenVariant(value, mapper, "Some", "None", "option");
    },
    unwrapOr(value, defaultValue) {
      return unwrapOrVariant(value, defaultValue, "Some");
    },
    isSome(value) {
      return isVariantTag(value, "Some");
    },
    isNone(value) {
      return isVariantTag(value, "None");
    }
  };

  const groundedStdLib = {
    wrap(value, citations) {
      const list = [];
      if (citations == null || citations === undefined) {
        // unsourced wrapper
      } else if (Array.isArray(citations)) {
        for (const item of citations) {
          const citation = normalizeGroundedCitation(item);
          if (citation) list.push(citation);
        }
      } else {
        const citation = normalizeGroundedCitation(citations);
        if (citation) list.push(citation);
      }
      return markDict({
        value,
        citations: list,
        sourced: list.length > 0
      });
    }
  };

  const capStamp = Symbol("malda.capability");

  function mintCap(kind, path, callee, name) {
    if (typeof path !== "string") {
      throw new Error((callee || kind) + "() path must be a string");
    }
    const fields = { kind, path };
    if (kind === "mcpCall" || (name != null && name !== undefined && name !== "")) {
      fields.name = name == null || name === undefined ? "" : String(name);
    }
    const token = markDict(fields);
    Object.defineProperty(token, capStamp, {
      value: true,
      enumerable: false,
      configurable: false
    });
    return Object.freeze(token);
  }

  function isCapToken(value, kind) {
    if (!value || typeof value !== "object" || value[capStamp] !== true) return false;
    if (kind == null || kind === undefined) return true;
    return value.kind === kind;
  }

  function requireCapToken(value, kind, callee) {
    if (!isCapToken(value)) {
      throw new Error(callee + "() expects an unforgeable capability token, not a string or object literal");
    }
    if (kind && value.kind !== kind) {
      throw new Error(callee + "() capability kind is '" + value.kind + "', expected '" + kind + "'");
    }
    return value;
  }

  function normalizeCapPath(path) {
    const raw = String(path == null ? "" : path).replace(/\\/g, "/");
    const isAbs = raw.startsWith("/");
    const parts = raw.split("/");
    const out = [];
    for (const part of parts) {
      if (part === "" || part === ".") continue;
      if (part === "..") {
        if (out.length > 0) out.pop();
        continue;
      }
      out.push(part);
    }
    const joined = out.join("/");
    return isAbs ? "/" + joined : joined;
  }

  function isPathUnderCap(root, path) {
    const r = normalizeCapPath(root);
    const p = normalizeCapPath(path);
    if (p === r) return true;
    if (r === "" || r === ".") return !p.startsWith("../") && p.indexOf("/../") < 0;
    return p.startsWith(r.endsWith("/") ? r : r + "/");
  }

  function capHostIoUnavailable(callee) {
    throw new Error(callee + "() file I/O is not available on the JavaScript backend");
  }

  function capHostOnly(callee) {
    throw new Error(callee + "() is not available on the JavaScript backend");
  }

  function hasDotDotSegment(value) {
    const raw = String(value == null ? "" : value).replace(/\\/g, "/");
    const cut = raw.search(/[?#]/);
    const path = cut >= 0 ? raw.slice(0, cut) : raw;
    return path.split("/").some((part) => part === "..");
  }

  function normalizeHttpPrefix(raw, callee) {
    let url;
    try {
      url = new URL(String(raw));
    } catch {
      throw new Error(callee + "() expects an absolute http or https URL");
    }
    if (url.protocol !== "http:" && url.protocol !== "https:") {
      throw new Error(callee + "() expects an absolute http or https URL");
    }
    let path = url.pathname === "/" ? "" : url.pathname.replace(/\/+$/, "");
    return url.origin + path;
  }

  function getHttpOrigin(prefix) {
    return new URL(prefix).origin;
  }

  function joinHttpPrefix(parent, relative) {
    const rel = String(relative).replace(/\\/g, "/").trim();
    if (rel.startsWith("//")) {
      throw new Error("confine() path '" + relative + "' is not under capability origin '" + parent + "'");
    }
    if (rel.startsWith("/")) {
      const path = rel.split("?")[0].split("#")[0].replace(/\/+$/, "");
      return getHttpOrigin(parent) + path;
    }
    const relPath = rel.split("?")[0].split("#")[0].replace(/^\/+|\/+$/g, "");
    return relPath.length === 0 ? parent : parent.replace(/\/+$/, "") + "/" + relPath;
  }

  function isHttpUnder(parent, child) {
    let p;
    let c;
    try {
      p = new URL(parent);
      c = new URL(child);
    } catch {
      return false;
    }
    if (p.protocol !== c.protocol || p.host !== c.host) return false;
    const pp = p.pathname === "/" ? "" : p.pathname.replace(/\/+$/, "");
    const cp = c.pathname === "/" ? "" : c.pathname.replace(/\/+$/, "");
    if (pp.length === 0) return true;
    if (pp === cp) return true;
    return cp.startsWith(pp + "/");
  }

  function parseArgv(value, callee) {
    if (typeof value === "string") {
      return value.trim().length === 0 ? [] : value.trim().split(/\s+/);
    }
    if (Array.isArray(value)) {
      return value.map((item) => {
        if (typeof item !== "string") {
          throw new Error(callee + "() prefix entries must be strings");
        }
        return item;
      }).filter((item) => item.trim().length > 0);
    }
    throw new Error(callee + "() prefix must be a string or an array of strings");
  }

  function rejectUnsafeShellArg(arg, callee) {
    if (!arg || String(arg).trim().length === 0) {
      throw new Error(callee + "() prefix cannot contain an empty argument");
    }
    if (hasDotDotSegment(arg) || /^([A-Za-z]:|[\\/])/.test(arg)) {
      throw new Error(callee + "() argument '" + arg + "' is not allowed under a shell capability");
    }
  }

  function confineHttp(parent, relative) {
    if (hasDotDotSegment(relative)) {
      throw new Error("confine() path '" + relative + "' is not under capability origin '" + parent.path + "'");
    }
    const pathPart = String(relative).trim().split("?")[0].split("#")[0];
    let combined = parent.path;
    if (pathPart.length > 0) {
      try {
        combined = /^https?:\/\//i.test(pathPart)
          ? normalizeHttpPrefix(pathPart, "confine")
          : joinHttpPrefix(parent.path, pathPart);
      } catch (err) {
        throw new Error("confine() path '" + relative + "' is not under capability origin '" + parent.path + "'");
      }
    }
    if (!isHttpUnder(parent.path, combined)) {
      throw new Error("confine() path '" + relative + "' is not under capability origin '" + parent.path + "'");
    }
    return mintCap(parent.kind, combined, "confine");
  }

  function confineMcp(parent, tool) {
    if (typeof tool !== "string" || tool.trim().length === 0) {
      throw new Error("confine() tool name must be a non-empty string");
    }
    if (tool.indexOf("/") >= 0 || tool.indexOf("\\") >= 0 || hasDotDotSegment(tool)) {
      throw new Error("confine() tool '" + tool + "' is not under capability server '" + parent.path + "'");
    }
    if (parent.name && parent.name !== tool) {
      throw new Error("confine() tool '" + tool + "' is not under capability tool '" + parent.name + "'");
    }
    return mintCap(parent.kind, parent.path, "confine", tool);
  }

  function confineShell(parent, relative) {
    const extra = parseArgv(relative, "confine");
    extra.forEach((part) => rejectUnsafeShellArg(part, "confine"));
    const combined = parseArgv(parent.path, "confine").concat(extra);
    if (combined.length === 0) {
      throw new Error("confine() shell prefix cannot be empty");
    }
    return mintCap(parent.kind, combined.join(" "), "confine");
  }

  const capStdLib = {
    fileRead(path) {
      return mintCap("fileRead", path, "fileRead");
    },
    fileWrite(path) {
      return mintCap("fileWrite", path, "fileWrite");
    },
    dirList(path) {
      return mintCap("dirList", path, "dirList");
    },
    httpGet(origin) {
      return mintCap("httpGet", normalizeHttpPrefix(origin, "httpGet"), "httpGet");
    },
    mcpCall(server, tool) {
      if (typeof server !== "string") {
        throw new Error("mcpCall() path must be a string");
      }
      return mintCap("mcpCall", server, "mcpCall", tool == null ? "" : String(tool));
    },
    shell(prefix) {
      const parts = parseArgv(prefix, "shell");
      if (parts.length === 0) {
        throw new Error("shell() prefix cannot be empty");
      }
      parts.forEach((part) => rejectUnsafeShellArg(part, "shell"));
      return mintCap("shell", parts.join(" "), "shell");
    },
    is(value, kind) {
      return isCapToken(value, kind);
    },
    confine(token, relativePath) {
      const parent = requireCapToken(token, null, "confine");
      if (parent.kind === "httpGet") {
        if (typeof relativePath !== "string") {
          throw new Error("confine() path must be a string");
        }
        return confineHttp(parent, relativePath);
      }
      if (parent.kind === "mcpCall") {
        return confineMcp(parent, relativePath);
      }
      if (parent.kind === "shell") {
        return confineShell(parent, relativePath);
      }
      if (typeof relativePath !== "string") {
        throw new Error("confine() path must be a string");
      }
      const rooted = relativePath.startsWith("/") || /^[A-Za-z]:[\\/]/.test(relativePath);
      const combined = rooted
        ? relativePath
        : (parent.path === "" || parent.path === "."
          ? relativePath
          : String(parent.path).replace(/[/\\]+$/, "") + "/" + relativePath.replace(/^[/\\]+/, ""));
      if (!isPathUnderCap(parent.path, combined)) {
        throw new Error("confine() path '" + relativePath + "' is not under capability path '" + parent.path + "'");
      }
      return mintCap(parent.kind, combined, "confine");
    },
    read() { capHostIoUnavailable("read"); },
    write() { capHostIoUnavailable("write"); },
    list() { capHostIoUnavailable("list"); },
    fetch() { capHostOnly("fetch"); },
    invoke() { capHostOnly("invoke"); },
    run() { capHostOnly("run"); }
  };

  function normalizeGroundedCitation(item) {
    if (item == null || item === undefined) return null;
    if (typeof item === "string") {
      const source = item.trim();
      return source.length === 0 ? null : markDict({ source });
    }
    if (typeof item !== "object" || Array.isArray(item)) return null;
    const sourceRaw = item.source || item.filePath || "";
    const source = typeof sourceRaw === "string" && sourceRaw.trim().length > 0
      ? sourceRaw.trim()
      : "graph-memory";
    const citation = { source };
    const idRaw = item.id || item.nodeId;
    if (typeof idRaw === "string" && idRaw.trim().length > 0) citation.id = idRaw.trim();
    if (item.span != null && item.span !== undefined) citation.span = item.span;
    return markDict(citation);
  }

  function createSeededRandom(seed) {
    let state = (coerceToInt(seed) >>> 0) || 1;
    return {
      nextInt(minValue, maxValue) {
        state = (Math.imul(state, 1664525) + 1013904223) >>> 0;
        const unit = state / 4294967296;
        const min = coerceToInt(minValue);
        const max = coerceToInt(maxValue);
        const range = (max - min) + 1;
        return min + Math.floor(unit * range);
      }
    };
  }

  async function runPropertyBuiltin(registry, propertyName, iterationsValue, seedValue) {
    const name = coerceToString(propertyName);
    const iterations = coerceToInt(iterationsValue);
    const seed = coerceToInt(seedValue);
    if (iterations <= 0) {
      throw new Error("runProperty iterations must be > 0");
    }

    const entry = registry[name];
    if (!entry || typeof entry.fn !== "function") {
      throw new Error("Property '" + name + "' was not found.");
    }

    const random = createSeededRandom(seed);
    for (let trial = 1; trial <= iterations; trial++) {
      const args = (entry.parameters || []).map(() => random.nextInt(-100, 100));
      let passed = true;
      let error = null;
      try {
        let result = entry.fn(...args);
        if (result && typeof result.then === "function") {
          result = await result;
        }
        if (result === false) {
          passed = false;
          error = "Property returned false.";
        }
      } catch (err) {
        passed = false;
        error = err && err.message ? err.message : String(err);
      }

      if (!passed) {
        return markDict({
          propertyName: name,
          passed: false,
          iterations,
          seed,
          failedTrial: trial,
          error,
          counterexample: null,
          shrunkCounterexample: null
        });
      }
    }

    return markDict({
      propertyName: name,
      passed: true,
      iterations,
      seed,
      failedTrial: null,
      error: null,
      counterexample: null,
      shrunkCounterexample: null
    });
  }

  function throwMalda(value) {
    const error = new Error("MALDA");
    error.__maldaValue = value;
    throw error;
  }

  function unwrapMaldaException(error) {
    if (error && Object.prototype.hasOwnProperty.call(error, "__maldaValue")) {
      return error.__maldaValue;
    }
    if (error && typeof error.message === "string") {
      return error.message;
    }
    return error;
  }

  function arrayAppend(array, value) {
    if (isBuffer(array)) throw bufNoMember();
    const entryResult = callMemberEntry(array, "append", [value]);
    if (entryResult !== noMemberEntry) {
      return entryResult;
    }
    if (!Array.isArray(array)) {
      throw new Error("append() expects an array");
    }
    array.push(value);
    return array;
  }

  function nullCoalesce(left, rightFactory) {
    if (left === null || left === undefined) {
      return rightFactory();
    }
    return left;
  }

  function getMemberNullSafe(object, member) {
    if (object === null || object === undefined) {
      return null;
    }
    return object[member];
  }

  function getIndexNullSafe(object, index) {
    if (object === null || object === undefined) {
      return null;
    }
    return getIndex(object, index);
  }

  // Array reads and writes with the interpreter's checks: a read outside 0..length-1 throws,
  // and a write past the end pads with null (JavaScript would leave holes). A string is not
  // indexable. Dicts and host objects keep plain JavaScript indexing.
  function arrayIndex(index) {
    if (typeof index !== "number" || !Number.isInteger(index)) {
      throw new Error("Array index must be an integer.");
    }
    return index;
  }

  // getIndex / setIndex stay small so V8 inlines them into hot loops; buffers and objects take
  // the second function.
  function getIndex(object, index) {
    if (Array.isArray(object)) {
      const i = arrayIndex(index);
      if (i < 0 || i >= object.length) {
        throw new Error("Array index out of bounds.");
      }
      return object[i];
    }
    return getIndexOther(object, index);
  }

  function getIndexOther(object, index) {
    if (typeof object === "string") {
      throw new Error("Only arrays can be indexed with integers, or objects/dictionaries can be indexed with strings.");
    }
    if (isBuffer(object)) {
      return object[bufIndex(object, index)];
    }
    return object[index];
  }

  function setIndex(object, index, value) {
    if (Array.isArray(object)) {
      const i = arrayIndex(index);
      if (i < 0) {
        throw new Error("Array index out of bounds.");
      }
      while (object.length < i) {
        object.push(null);
      }
      object[index] = value;
      return;
    }
    setIndexOther(object, index, value);
  }

  function setIndexOther(object, index, value) {
    if (typeof object === "string") {
      throw new Error("Only arrays can be indexed.");
    }
    if (isBuffer(object)) {
      const i = bufIndex(object, index);
      object[i] = bufRequireNumber(object, value);
      return;
    }
    object[index] = value;
  }

  // b[i] on a variable the compiler knows holds a buffer: an in-range integer index (and a
  // number on write) takes the fast path; anything else gets the full check and its error.
  // A typed array reads undefined exactly when a numeric index is out of range or not an integer.
  function bufGet(buffer, index) {
    const value = typeof index === "number" ? buffer[index] : undefined;
    return value !== undefined ? value : getIndexOther(buffer, index);
  }

  function bufSet(buffer, index, value) {
    if ((index >>> 0) === index && index < buffer.length && typeof value === "number") {
      buffer[index] = value;
      return;
    }
    setIndexOther(buffer, index, value);
  }

  // `a[i]++` / `--a[i]`: read and write through getIndex / setIndex (range checks, buffers).
  function incrementIndex(object, index, delta, returnOld) {
    const old = coerceToFloat(getIndex(object, index));
    setIndex(object, index, old + delta);
    return returnOld ? old : old + delta;
  }

  // MALDA `/` and `%` throw on a zero divisor instead of giving Infinity or NaN.
  function divide(left, right) {
    if (right === 0) {
      throw new Error("Division by zero.");
    }
    return left / right;
  }

  function modulo(left, right) {
    if (right === 0) {
      throw new Error("Division by zero.");
    }
    return left % right;
  }

  function matchLiteral(patternValue, runtimeValue) {
    if (patternValue === null) {
      return runtimeValue === null || runtimeValue === undefined;
    }
    if (typeof patternValue === "boolean") {
      return typeof runtimeValue === "boolean" && runtimeValue === patternValue;
    }
    if (typeof patternValue === "string") {
      return typeof runtimeValue === "string" && runtimeValue === patternValue;
    }
    if (typeof patternValue === "number") {
      if (typeof runtimeValue !== "number" || Number.isNaN(runtimeValue)) return false;
      if (Number.isInteger(patternValue)) {
        return Number.isInteger(runtimeValue) && runtimeValue === patternValue;
      }
      return Math.abs(runtimeValue - patternValue) < 0.0001;
    }
    return false;
  }

  function mergeBindings(target, source) {
    const keys = Object.keys(source);
    for (let i = 0; i < keys.length; i++) {
      target[keys[i]] = source[keys[i]];
    }
  }

  function matchPatternInternal(pattern, value, bindings) {
    if (!pattern || typeof pattern !== "object") {
      return false;
    }

    switch (pattern.type) {
      case "Literal":
        return matchLiteral(pattern.value, value);
      case "Identifier":
        bindings[coerceToString(pattern.name)] = value;
        return true;
      case "Equals":
        return equals(pattern.value, value);
      case "Wildcard":
        return true;
      case "Variant": {
        if (!isVariant(value)) return false;
        const payloadPatterns = Array.isArray(pattern.payloadPatterns) ? pattern.payloadPatterns : [];
        const payloadValues = variantPayload(value);
        if (variantTag(value) !== coerceToString(pattern.tag)) return false;
        if (payloadValues.length !== payloadPatterns.length) return false;
        for (let i = 0; i < payloadPatterns.length; i++) {
          const localBindings = {};
          if (!matchPatternInternal(payloadPatterns[i], payloadValues[i], localBindings)) {
            return false;
          }
          mergeBindings(bindings, localBindings);
        }
        return true;
      }
      case "Array": {
        if (!Array.isArray(value)) return false;
        const elements = Array.isArray(pattern.elements) ? pattern.elements : [];
        const rest = pattern.rest && typeof pattern.rest === "object" ? pattern.rest : null;
        if (!rest && value.length !== elements.length) return false;
        if (rest && value.length < elements.length) return false;

        for (let i = 0; i < elements.length; i++) {
          const localBindings = {};
          if (!matchPatternInternal(elements[i], value[i], localBindings)) {
            return false;
          }
          mergeBindings(bindings, localBindings);
        }

        if (rest && typeof rest.name === "string" && rest.name.length > 0) {
          bindings[rest.name] = value.slice(elements.length);
        }
        return true;
      }
      case "Object": {
        if (value === null || value === undefined || typeof value !== "object") return false;
        if (Array.isArray(value) || isVariant(value)) return false;

        const properties = Array.isArray(pattern.properties) ? pattern.properties : [];
        for (let i = 0; i < properties.length; i++) {
          const prop = properties[i];
          const key = coerceToString(prop.key);
          if (!Object.prototype.hasOwnProperty.call(value, key)) {
            return false;
          }

          const propValue = value[key];
          if (prop.pattern) {
            const localBindings = {};
            if (!matchPatternInternal(prop.pattern, propValue, localBindings)) {
              return false;
            }
            mergeBindings(bindings, localBindings);
          } else if (typeof prop.bindingName === "string" && prop.bindingName.length > 0) {
            bindings[prop.bindingName] = propValue;
          }
        }

        return true;
      }
      case "Rest":
        // Rest patterns are only valid inside array patterns.
        return false;
      default:
        throw new Error("Unknown pattern type: " + coerceToString(pattern.type));
    }
  }

  function matchPattern(pattern, value) {
    const bindings = {};
    const matched = matchPatternInternal(pattern, value, bindings);
    return { matched, bindings };
  }

  function resolveElement(target) {
    if (typeof document === "undefined") {
      throw new Error("mlRuntime.dom.* requires a browser document.");
    }

    if (typeof target === "string") {
      return document.querySelector(target);
    }

    return target || null;
  }

  function requireBrowserApi(apiName) {
    if (typeof document === "undefined" || typeof window === "undefined") {
      throw new Error(apiName + " requires a browser environment.");
    }
  }

  function toFiniteNumber(value, fallback) {
    const numberValue = Number(value);
    return Number.isFinite(numberValue) ? numberValue : fallback;
  }

  // Gamepad snapshot shared by game.* and three.*. Inside a loop frame
  // (beginFrame/endFrame) reads see one poll and press/release edges; outside
  // a frame each read polls again and edges stay empty.
  function createGamepadInput() {
    const pad = {
      connected: new Set(),
      down: new Set(),
      prev: new Set(),
      pressed: new Set(),
      released: new Set(),
      axes: {},
      frameActive: false
    };

    function buttonKey(index, button) {
      const padIndex = index === null || index === undefined ? 0 : coerceToInt(index);
      return String(padIndex) + ":" + String(coerceToInt(button));
    }

    function poll() {
      pad.connected.clear();
      pad.down.clear();
      pad.axes = {};
      let pads = null;
      try {
        if (typeof navigator !== "undefined" && typeof navigator.getGamepads === "function") {
          pads = navigator.getGamepads();
        }
      } catch (_error) {
        pads = null;
      }
      if (!pads) {
        return;
      }

      const count = typeof pads.length === "number" ? pads.length : 0;
      for (let i = 0; i < count; i++) {
        const gamepad = pads[i];
        if (!gamepad) {
          continue;
        }
        pad.connected.add(i);
        const axes = gamepad.axes || [];
        for (let a = 0; a < axes.length; a++) {
          pad.axes[buttonKey(i, a)] = Math.min(1, Math.max(-1, toFiniteNumber(axes[a], 0)));
        }
        const buttons = gamepad.buttons || [];
        for (let b = 0; b < buttons.length; b++) {
          const button = buttons[b];
          const isPressed = button && typeof button === "object" ? !!button.pressed : !!button;
          if (isPressed) {
            pad.down.add(buttonKey(i, b));
          }
        }
      }
    }

    function ensureSnapshot() {
      if (!pad.frameActive) {
        poll();
      }
    }

    return {
      reset() {
        pad.connected.clear();
        pad.down.clear();
        pad.prev.clear();
        pad.pressed.clear();
        pad.released.clear();
        pad.axes = {};
        pad.frameActive = false;
      },
      beginFrame() {
        poll();
        pad.pressed.clear();
        pad.released.clear();
        for (const key of pad.down) {
          if (!pad.prev.has(key)) pad.pressed.add(key);
        }
        for (const key of pad.prev) {
          if (!pad.down.has(key)) pad.released.add(key);
        }
        pad.prev = new Set(pad.down);
        pad.frameActive = true;
      },
      endFrame() {
        pad.pressed.clear();
        pad.released.clear();
        pad.frameActive = false;
      },
      isConnected(index) {
        ensureSnapshot();
        return pad.connected.has(index === null || index === undefined ? 0 : coerceToInt(index));
      },
      getAxis(index, axis, deadzone) {
        ensureSnapshot();
        const value = pad.axes[buttonKey(index, axis)];
        const raw = typeof value === "number" ? value : 0;
        if (deadzone === undefined || deadzone === null) {
          return raw;
        }
        const zone = Math.min(1, Math.max(0, toFiniteNumber(deadzone, 0)));
        return Math.abs(raw) <= zone ? 0 : raw;
      },
      isButtonDown(index, button) {
        ensureSnapshot();
        return pad.down.has(buttonKey(index, button));
      },
      wasButtonPressed(index, button) {
        return pad.pressed.has(buttonKey(index, button));
      },
      wasButtonReleased(index, button) {
        return pad.released.has(buttonKey(index, button));
      }
    };
  }

  const actorsRuntime = (() => {
    const cells = new Map();
    const callbacks = new Map();
    let nextActorId = 1;
    let nextCorrelationId = 1;
    let currentContext = null;

    function isActorRef(value) {
      return !!(value && typeof value === "object" && value.__maldaActorRef === true && typeof value.id === "number");
    }

    function getCellOrThrow(actorRef) {
      if (!isActorRef(actorRef)) {
        throw new Error("Expected ActorRef.");
      }

      const cell = cells.get(actorRef.id);
      if (!cell) {
        throw new Error("Unknown actor reference.");
      }

      return cell;
    }

    function enqueueReceiveValue(cell, value) {
      if (cell.receiveResolvers.length > 0) {
        const resolve = cell.receiveResolvers.shift();
        resolve(value);
        return;
      }

      cell.receiveQueue.push(value);
    }

    function normalizeArgs(handler, args) {
      const expected = typeof handler.length === "number" ? handler.length : args.length;
      if (expected <= 0) return [];

      const result = [];
      for (let i = 0; i < expected; i++) {
        result.push(i < args.length ? args[i] : null);
      }
      return result;
    }

    function schedule(cell) {
      if (cell.processing || cell.stopped) {
        return;
      }

      cell.processing = true;
      Promise.resolve().then(() => processCell(cell));
    }

    async function processCell(cell) {
      while (cell.queue.length > 0 && !cell.stopped) {
        const invocation = cell.queue.shift();
        const previousContext = currentContext;
        currentContext = {
          self: cell.ref,
          sender: invocation.sender,
          correlationId: invocation.correlationId,
          remoteCorrelationId: invocation.remoteCorrelationId || null,
          cell
        };

        try {
          if (typeof invocation.action === "function") {
            await invocation.action();
            continue;
          }

          for (let i = 0; i < invocation.args.length; i++) {
            enqueueReceiveValue(cell, invocation.args[i]);
          }

          const handlerName = invocation.handlerName === null || invocation.handlerName === undefined || invocation.handlerName === ""
            ? "handle"
            : coerceToString(invocation.handlerName);
          const handler = cell.actor[handlerName];
          if (typeof handler !== "function") {
            throw new Error("Actor handler not found: " + handlerName);
          }

          const normalizedArgs = normalizeArgs(handler, invocation.args);
          const maybePromise = handler.apply(cell.actor, normalizedArgs);
          if (maybePromise && typeof maybePromise.then === "function") {
            await maybePromise;
          }
        } catch (error) {
          // A worker actor reports a failed message and keeps going (like host actors).
          if (!cell.onError) {
            throw error;
          }
          cell.onError(error);
        } finally {
          currentContext = previousContext;
        }
      }

      cell.processing = false;
      if (cell.queue.length > 0 && !cell.stopped) {
        schedule(cell);
      }
    }

    function spawn(actorFactoryOrInstance, ...args) {
      let actor = actorFactoryOrInstance;
      if (typeof actorFactoryOrInstance === "function") {
        actor = actorFactoryOrInstance(...args);
      }

      if (actor === null || actor === undefined || typeof actor !== "object") {
        throw new Error("spawn() expects an actor object instance or a factory function.");
      }

      const id = nextActorId++;
      const ref = { __maldaActorRef: true, id };
      const cell = {
        id,
        ref,
        actor,
        queue: [],
        receiveQueue: [],
        receiveResolvers: [],
        processing: false,
        stopped: false
      };
      cells.set(id, cell);
      return ref;
    }

    function send(targetRef, handlerNameOrNull, ...args) {
      const cell = getCellOrThrow(targetRef);
      if (cell.stopped) {
        return null;
      }

      if (cell.port) {
        postToWorker(cell, handlerNameOrNull, args || [], null);
        return null;
      }

      cell.queue.push({
        handlerName: handlerNameOrNull,
        args: args || [],
        sender: null,
        correlationId: null
      });
      schedule(cell);
      return null;
    }

    function sendWithCallback(senderRef, targetRef, handlerNameOrNull, callbackFn, timeoutMsOrNull, timeoutErrFnOrNull, ...args) {
      if (typeof callbackFn !== "function") {
        throw new Error("sendWithCallback requires callback to be a function.");
      }

      const senderCell = getCellOrThrow(senderRef);
      const targetCell = getCellOrThrow(targetRef);

      if (senderCell.stopped || targetCell.stopped) {
        return null;
      }

      // Checked before the callback is registered: a value that cannot cross throws here.
      const wire = targetCell.port ? wireMessage(targetCell.workerName, args || []) : null;
      const correlationId = "corr_" + nextCorrelationId++;
      const callbackRecord = {
        senderCell,
        callbackFn,
        timeoutErrFn: typeof timeoutErrFnOrNull === "function" ? timeoutErrFnOrNull : null,
        timeoutHandle: null
      };
      callbacks.set(correlationId, callbackRecord);

      if (timeoutMsOrNull !== null && timeoutMsOrNull !== undefined) {
        const timeoutMs = Math.max(0, coerceToInt(timeoutMsOrNull));
        callbackRecord.timeoutHandle = setTimeout(() => {
          const active = callbacks.get(correlationId);
          if (!active) {
            return;
          }

          callbacks.delete(correlationId);
          if (active.senderCell.stopped) {
            return;
          }

          active.senderCell.queue.push({
            handlerName: null,
            args: [],
            sender: null,
            correlationId: null,
            action: async () => {
              if (active.timeoutErrFn) {
                await active.timeoutErrFn("Request timed out.");
              }
            }
          });
          schedule(active.senderCell);
        }, timeoutMs);
      }

      if (targetCell.port) {
        targetCell.port.post({ t: "send", handler: handlerName(handlerNameOrNull), args: wire.value, corr: correlationId }, wire.transfers);
        return null;
      }

      targetCell.queue.push({
        handlerName: handlerNameOrNull,
        args: args || [],
        sender: senderRef,
        correlationId
      });
      schedule(targetCell);
      return null;
    }

    function getSelf() {
      if (!currentContext || !currentContext.self) {
        throw new Error("getSelf() can only be used inside an actor handler.");
      }
      return currentContext.self;
    }

    function reply(value) {
      if (currentContext && currentContext.remoteCorrelationId) {
        // A worker actor answering a send from another thread.
        const wire = wireMessage(workerHomeName, value);
        workerPort.post({ t: "reply", corr: currentContext.remoteCorrelationId, value: wire.value }, wire.transfers);
        currentContext.remoteCorrelationId = null;
        return null;
      }

      if (!currentContext || !currentContext.correlationId) {
        throw new Error("reply() must be called while handling a callback-enabled send.");
      }

      deliverReply(currentContext.correlationId, value);
      return null;
    }

    function deliverReply(correlationId, value) {
      const record = callbacks.get(correlationId);
      if (!record) {
        return null;
      }

      callbacks.delete(correlationId);
      if (record.timeoutHandle !== null) {
        clearTimeout(record.timeoutHandle);
      }

      if (!record.senderCell.stopped) {
        record.senderCell.queue.push({
          handlerName: null,
          args: [],
          sender: null,
          correlationId: null,
          action: async () => {
            await record.callbackFn(value);
          }
        });
        schedule(record.senderCell);
      }

      return null;
    }

    function receiveAsync() {
      if (!currentContext || !currentContext.cell) {
        throw new Error("receive() can only be used inside an actor handler.");
      }

      const cell = currentContext.cell;
      if (cell.receiveQueue.length > 0) {
        return Promise.resolve(cell.receiveQueue.shift());
      }

      if (cell.stopped) {
        return Promise.resolve(null);
      }

      return new Promise((resolve) => {
        cell.receiveResolvers.push(resolve);
      });
    }

    function stop(actorRef) {
      const cell = getCellOrThrow(actorRef);
      if (cell.port && !cell.stopped) {
        cell.port.terminate();
      }
      cell.stopped = true;
      cell.queue.length = 0;
      while (cell.receiveResolvers.length > 0) {
        const resolve = cell.receiveResolvers.shift();
        resolve(null);
      }
      return null;
    }

    async function shutdownAsync() {
      const values = Array.from(cells.values());
      const terminating = [];
      for (let i = 0; i < values.length; i++) {
        if (values[i].port && !values[i].stopped) {
          terminating.push(values[i].port.terminate());
        }
        values[i].stopped = true;
        values[i].queue.length = 0;
        while (values[i].receiveResolvers.length > 0) {
          const resolve = values[i].receiveResolvers.shift();
          resolve(null);
        }
      }

      callbacks.clear();
      await Promise.all(terminating);
      return null;
    }

    // ---- @worker() actors ----
    // A worker actor runs in a Web Worker (worker_threads on Node) started from this runtime's
    // own source plus the program's __maldaWorkerScope function, so no extra file is needed and a
    // page opened from file:// works. The spawning thread keeps a proxy cell with a port: sends
    // and spawn arguments are posted to the worker, replies come back to the sender's callback.
    // What crosses follows structured clone, checked first so an error names the value (same
    // rules and wording as WorkerBoundary on the interpreter and C#).
    const transferMarks = new WeakSet();
    const workerUrls = new Map();
    let workerPort = null;
    let workerHomeName = null;

    function markTransfer(buffer) {
      transferMarks.add(buffer);
      return buffer;
    }

    function crossError(what, actorName) {
      return new Error(what + " cannot cross the boundary of worker actor '" + actorName + "': only null, bools, numbers, strings, arrays, dicts, variants and buffers can.");
    }

    function handlerName(handlerNameOrNull) {
      return handlerNameOrNull === null || handlerNameOrNull === undefined ? null : coerceToString(handlerNameOrNull);
    }

    // A copy structured clone carries intact (the hidden dict marker becomes a visible field),
    // plus the ArrayBuffers of the buffers marked by buf.transfer.
    function wireMessage(actorName, value) {
      const transfers = [];
      return { value: toWire(value, actorName, transfers, new Map()), transfers };
    }

    function toWire(value, actorName, transfers, copies) {
      if (value === null || value === undefined) return null;
      const type = typeof value;
      if (type === "number" || type === "string" || type === "boolean") return value;
      if (type === "function") throw crossError("A function", actorName);
      if (type !== "object") throw crossError("A class instance or host object", actorName);
      if (copies.has(value)) return copies.get(value);
      if (isActorRef(value)) throw crossError("An actor reference", actorName);
      if (isBuffer(value)) {
        if (transferMarks.has(value)) {
          transferMarks.delete(value);
          if (transfers.indexOf(value.buffer) < 0) transfers.push(value.buffer);
        }
        copies.set(value, value);
        return value;
      }
      if (Array.isArray(value)) {
        const copy = [];
        copies.set(value, copy);
        for (let i = 0; i < value.length; i++) copy.push(toWire(value[i], actorName, transfers, copies));
        return copy;
      }
      const proto = Object.getPrototypeOf(value);
      if (proto !== Object.prototype && proto !== null) throw crossError("A class instance or host object", actorName);
      const copy = {};
      copies.set(value, copy);
      if (isMaldaDict(value)) copy.__maldaWireDict = true;
      const keys = Object.keys(value);
      for (let i = 0; i < keys.length; i++) copy[keys[i]] = toWire(value[keys[i]], actorName, transfers, copies);
      return copy;
    }

    function fromWire(value, seen) {
      if (value === null || typeof value !== "object" || isBuffer(value)) return value;
      seen = seen || new Set();
      if (seen.has(value)) return value;
      seen.add(value);
      if (Array.isArray(value)) {
        for (let i = 0; i < value.length; i++) value[i] = fromWire(value[i], seen);
        return value;
      }
      const isDict = value.__maldaWireDict === true;
      delete value.__maldaWireDict;
      const keys = Object.keys(value);
      for (let i = 0; i < keys.length; i++) value[keys[i]] = fromWire(value[keys[i]], seen);
      return isDict ? markDict(value) : value;
    }

    function nodeWorkerThreads() {
      if (typeof process === "undefined" || !process.versions || !process.versions.node) return null;
      if (typeof process.getBuiltinModule === "function") return process.getBuiltinModule("worker_threads");
      return typeof require === "function" ? require("worker_threads") : null;
    }

    function errorText(error) {
      return error && typeof error.message === "string" ? coerceToString(unwrapMaldaException(error)) : String(error);
    }

    function createWorkerPort(scope) {
      const source = "(" + maldaJsRuntime.toString() + ")(globalThis);\n" +
        "const __maldaWorkerScope = " + scope.toString() + ";\n" +
        "globalThis.mlRuntime.actors.runWorker(__maldaWorkerScope);\n";
      if (typeof Worker === "function" && typeof Blob === "function" && typeof URL !== "undefined" && typeof URL.createObjectURL === "function") {
        let url = workerUrls.get(scope);
        if (!url) {
          url = URL.createObjectURL(new Blob([source], { type: "text/javascript" }));
          workerUrls.set(scope, url);
        }
        const worker = new Worker(url);
        return {
          post(message, transfers) { worker.postMessage(message, transfers || []); },
          listen(handler) {
            worker.onmessage = (event) => handler(event.data);
            worker.onerror = (event) => {
              if (event && typeof event.preventDefault === "function") event.preventDefault();
              handler({ t: "error", message: event && event.message ? event.message : "the worker failed to start" });
            };
          },
          terminate() { worker.terminate(); return null; }
        };
      }
      const threads = nodeWorkerThreads();
      if (threads) {
        const worker = new threads.Worker(source, { eval: true });
        return {
          post(message, transfers) { worker.postMessage(message, transfers || []); },
          listen(handler) {
            worker.on("message", handler);
            worker.on("error", (error) => handler({ t: "error", message: errorText(error) }));
          },
          terminate() { return worker.terminate(); }
        };
      }
      throw new Error("@worker() actors need Web Workers (or worker_threads on Node).");
    }

    function postToWorker(cell, handlerNameOrNull, args, correlationId) {
      const wire = wireMessage(cell.workerName, args);
      cell.port.post({ t: "send", handler: handlerName(handlerNameOrNull), args: wire.value, corr: correlationId }, wire.transfers);
    }

    function reportWorkerError(actorName, text) {
      const line = "Worker actor '" + actorName + "' error: " + text;
      if (workerPort) {
        workerPort.post({ t: "error", message: line });
      } else if (typeof console !== "undefined") {
        console.error(line);
      }
    }

    function onWorkerMessage(cell, message) {
      if (!message || cell.stopped) return;
      if (message.t === "print") {
        printText(message.text);
      } else if (message.t === "reply") {
        deliverReply(message.corr, fromWire(message.value));
      } else if (message.t === "error") {
        // A line from a nested worker already names its actor.
        if (/^Worker actor '/.test(message.message)) {
          if (workerPort) {
            workerPort.post(message);
          } else if (typeof console !== "undefined") {
            console.error(message.message);
          }
        } else {
          reportWorkerError(cell.workerName, message.message);
        }
      }
    }

    function spawnWorker(scope, actorName, args) {
      const wire = wireMessage(actorName, args || []);
      const port = createWorkerPort(scope);
      const id = nextActorId++;
      const ref = { __maldaActorRef: true, id };
      const cell = {
        id,
        ref,
        actor: null,
        port,
        workerName: actorName,
        queue: [],
        receiveQueue: [],
        receiveResolvers: [],
        processing: false,
        stopped: false
      };
      cells.set(id, cell);
      port.listen((message) => onWorkerMessage(cell, message));
      port.post({ t: "spawn", actor: actorName, args: wire.value }, wire.transfers);
      return ref;
    }

    // Runs inside the worker: builds the actor from the spawn message, then feeds it the sends.
    function runWorker(scope) {
      let port;
      const threads = nodeWorkerThreads();
      if (threads && threads.parentPort) {
        const parent = threads.parentPort;
        port = { post: (message, transfers) => parent.postMessage(message, transfers || []), listen: (handler) => parent.on("message", handler) };
      } else if (typeof self !== "undefined" && typeof self.postMessage === "function") {
        port = { post: (message, transfers) => self.postMessage(message, transfers || []), listen: (handler) => { self.onmessage = (event) => handler(event.data); } };
      } else {
        throw new Error("runWorker() runs only inside a worker.");
      }

      workerPort = port;
      printSink = (text) => port.post({ t: "print", text });
      let cell = null;
      let starting = null;
      const deliver = (message) => {
        cell.queue.push({
          handlerName: message.handler,
          args: fromWire(message.args),
          sender: null,
          correlationId: null,
          remoteCorrelationId: message.corr || null
        });
        schedule(cell);
      };
      port.listen((message) => {
        if (message.t === "spawn") {
          workerHomeName = message.actor;
          starting = Promise.resolve(scope()).then((classes) => {
            const Actor = classes[message.actor];
            const ref = spawn(new Actor(...fromWire(message.args)));
            cell = cells.get(ref.id);
            cell.onError = (error) => reportWorkerError(message.actor, errorText(error));
          }).catch((error) => {
            reportWorkerError(message.actor, errorText(error));
          });
        } else if (message.t === "send") {
          if (cell) {
            deliver(message);
          } else if (starting) {
            starting = starting.then(() => { if (cell) deliver(message); });
          }
        }
      });
      return null;
    }

    function callActorOrVoidStop(target) {
      if (isActorRef(target)) {
        return stop(target);
      }

      if (target && typeof target.stop === "function") {
        return target.stop();
      }

      return null;
    }

    return {
      spawn,
      send,
      sendWithCallback,
      reply,
      receiveAsync,
      getSelf,
      stop,
      shutdownAsync,
      callActorOrVoidStop,
      spawnWorker,
      runWorker,
      markTransfer,
      isActorRef
    };
  })();

  function isObject(value) {
    return value !== null && typeof value === "object" && !Array.isArray(value) && !isVariant(value);
  }

  function objectHasKey(object, key) {
    return isObject(object) && Object.prototype.hasOwnProperty.call(object, coerceToString(key));
  }

  function seedBuiltin(value) {
    const seed = coerceToInt(value);
    randomState = (seed >>> 0) || 1;
    return null;
  }

  function numericArray(name, value) {
    return getArray(value).map((item) => coerceToFloat(item));
  }

  function mathAbs(value) {
    if (typeof value === "number" && Number.isInteger(value)) {
      return Math.abs(value);
    }
    return Math.abs(coerceToFloat(value));
  }

  function mathSum(value) {
    return numericArray("sum", value).reduce((acc, item) => acc + item, 0);
  }

  function mathAverage(value) {
    const numbers = numericArray("average", value);
    if (numbers.length === 0) return 0;
    return mathSum(numbers) / numbers.length;
  }

  function mathBinaryExtreme(name, pick, left, right) {
    if (typeof left !== "number" || typeof right !== "number") {
      throw new Error(name + "() expects numbers");
    }
    return pick(left, right);
  }

  function mathArrayExtreme(name, pick, value) {
    const numbers = numericArray(name, value);
    if (numbers.length === 0) throw new Error(name + "() expects a non-empty array");
    return numbers.reduce((best, item) => pick(best, item));
  }

  function mathMax(value, other) {
    if (arguments.length === 2) {
      return mathBinaryExtreme("max", Math.max, value, other);
    }
    if (arguments.length !== 1) {
      throw new Error("max() expects 2 arguments or 1 array");
    }
    return mathArrayExtreme("max", Math.max, value);
  }

  function mathMin(value, other) {
    if (arguments.length === 2) {
      return mathBinaryExtreme("min", Math.min, value, other);
    }
    if (arguments.length !== 1) {
      throw new Error("min() expects 2 arguments or 1 array");
    }
    return mathArrayExtreme("min", Math.min, value);
  }

  // Interpreter clamp: bounds given in either order.
  function mathClamp(value, minValue, maxValue) {
    const n = coerceToFloat(value);
    let lo = coerceToFloat(minValue);
    let hi = coerceToFloat(maxValue);
    if (lo > hi) {
      const swap = lo;
      lo = hi;
      hi = swap;
    }
    return n < lo ? lo : (n > hi ? hi : n);
  }

  function requireNonNegativeDimension(value) {
    const n = coerceToFloat(value);
    if (!Number.isFinite(n) || n !== Math.trunc(n)) {
      throw new Error("zeros() expects integer dimensions");
    }
    if (n < 0) {
      throw new Error("zeros() dimensions must be >= 0");
    }
    return n;
  }

  function zeroRow(length) {
    const row = [];
    for (let i = 0; i < length; i++) {
      row.push(0);
    }
    return row;
  }

  function mathZeros(nOrRows, cols) {
    if (arguments.length < 1 || arguments.length > 2) {
      throw new Error("zeros() expects 1-2 arguments: (n, cols?)");
    }
    const n = requireNonNegativeDimension(nOrRows);
    if (arguments.length === 1) {
      return zeroRow(n);
    }
    const columnCount = requireNonNegativeDimension(cols);
    const rows = [];
    for (let i = 0; i < n; i++) {
      rows.push(zeroRow(columnCount));
    }
    return rows;
  }

  function neuralIsNumeric(value) {
    return typeof value === "number" && Number.isFinite(value);
  }

  function neuralAsNumeric(name, value) {
    const n = coerceToFloat(value);
    if (!Number.isFinite(n)) {
      throw new Error(name + "() expects numeric values");
    }
    return n;
  }

  function neuralIsVector(value) {
    return Array.isArray(value) && (value.length === 0 || !Array.isArray(value[0]));
  }

  function neuralIsMatrix(value) {
    return Array.isArray(value) && value.length > 0 && Array.isArray(value[0]);
  }

  function neuralRequireVector(name, value, which) {
    if (!Array.isArray(value) || neuralIsMatrix(value)) {
      throw new Error(name + "() expects a numeric vector as " + which + " argument");
    }
    const vector = [];
    for (let i = 0; i < value.length; i++) {
      vector.push(neuralAsNumeric(name, value[i]));
    }
    return vector;
  }

  function neuralRequireMatrix(name, value, which) {
    if (!neuralIsMatrix(value)) {
      throw new Error(name + "() expects a 2D numeric matrix as " + which + " argument");
    }
    const matrix = [];
    let width = -1;
    for (let i = 0; i < value.length; i++) {
      if (!Array.isArray(value[i])) {
        throw new Error(name + "() expects a 2D numeric matrix as " + which + " argument");
      }
      if (width < 0) {
        width = value[i].length;
      } else if (value[i].length !== width) {
        throw new Error(name + "() matrix rows must have the same length");
      }
      const row = [];
      for (let j = 0; j < value[i].length; j++) {
        row.push(neuralAsNumeric(name, value[i][j]));
      }
      matrix.push(row);
    }
    return matrix;
  }

  function mathDot(a, b) {
    if (arguments.length !== 2) {
      throw new Error("dot() expects 2 arguments: (a, b)");
    }
    const left = neuralRequireVector("dot", a, "first");
    const right = neuralRequireVector("dot", b, "second");
    if (left.length === 0 || right.length === 0 || left.length !== right.length) {
      throw new Error("dot() expects two non-empty numeric vectors of the same length");
    }
    const leftF = Float64Array.from(left);
    const rightF = Float64Array.from(right);
    let sum = 0;
    for (let i = 0; i < leftF.length; i++) sum += leftF[i] * rightF[i];
    return sum;
  }

  function mathMatMul(a, b) {
    if (arguments.length !== 2) {
      throw new Error("matmul() expects 2 arguments: (a, b)");
    }
    const leftIsMatrix = neuralIsMatrix(a);
    const rightIsMatrix = neuralIsMatrix(b);
    if (!leftIsMatrix && !neuralIsVector(a)) {
      throw new Error("matmul() expects numeric vectors or 2D matrices");
    }
    if (!rightIsMatrix && !neuralIsVector(b)) {
      throw new Error("matmul() expects numeric vectors or 2D matrices");
    }
    if (leftIsMatrix && rightIsMatrix) {
      const left = neuralRequireMatrix("matmul", a, "first");
      const right = neuralRequireMatrix("matmul", b, "second");
      if (left.length === 0 || right.length === 0 || left[0].length === 0 || right[0].length === 0) {
        throw new Error("matmul() expects non-empty matrices");
      }
      if (left[0].length !== right.length) {
        throw new Error("matmul() inner dimensions must match");
      }
      return neuralGemmRows(left, right, null);
    }
    if (leftIsMatrix) {
      const left = neuralRequireMatrix("matmul", a, "first");
      const x = neuralRequireVector("matmul", b, "second");
      if (left.length === 0 || left[0].length === 0 || x.length === 0) {
        throw new Error("matmul() expects non-empty matrices");
      }
      if (left[0].length !== x.length) {
        throw new Error("matmul() inner dimensions must match");
      }
      const out = [];
      for (let i = 0; i < left.length; i++) {
        let sum = 0;
        for (let k = 0; k < x.length; k++) {
          sum += left[i][k] * x[k];
        }
        out.push(sum);
      }
      return out;
    }
    const v = neuralRequireVector("matmul", a, "first");
    const m = neuralRequireMatrix("matmul", b, "second");
    if (v.length === 0 || m.length === 0 || m[0].length === 0) {
      throw new Error("matmul() expects non-empty matrices");
    }
    if (v.length !== m.length) {
      throw new Error("matmul() inner dimensions must match");
    }
    const out = [];
    for (let j = 0; j < m[0].length; j++) {
      let sum = 0;
      for (let k = 0; k < v.length; k++) {
        sum += v[k] * m[k][j];
      }
      out.push(sum);
    }
    return out;
  }

  function mathTranspose(matrix) {
    if (arguments.length !== 1) {
      throw new Error("transpose() expects 1 argument: (matrix)");
    }
    const src = neuralRequireMatrix("transpose", matrix, "first");
    if (src.length === 0) {
      return [];
    }
    const out = [];
    for (let j = 0; j < src[0].length; j++) {
      const row = [];
      for (let i = 0; i < src.length; i++) {
        row.push(src[i][j]);
      }
      out.push(row);
    }
    return out;
  }

  function mathSigmoidScalar(x) {
    if (x < -20) {
      return 0;
    }
    if (x > 20) {
      return 1;
    }
    return 1 / (1 + Math.exp(-x));
  }

  function mathMapNumeric(name, value, fn) {
    if (neuralIsNumeric(coerceToFloat(value)) && !Array.isArray(value)) {
      return fn(neuralAsNumeric(name, value));
    }
    if (neuralIsMatrix(value)) {
      const matrix = neuralRequireMatrix(name, value, "first");
      const out = [];
      for (let i = 0; i < matrix.length; i++) {
        const row = [];
        for (let j = 0; j < matrix[i].length; j++) {
          row.push(fn(matrix[i][j]));
        }
        out.push(row);
      }
      return out;
    }
    if (Array.isArray(value)) {
      const vector = neuralRequireVector(name, value, "first");
      const out = [];
      for (let i = 0; i < vector.length; i++) {
        out.push(fn(vector[i]));
      }
      return out;
    }
    throw new Error(name + "() expects a number or a numeric array");
  }

  function mathRelu(x) {
    if (arguments.length !== 1) {
      throw new Error("relu() expects 1 argument: (x)");
    }
    return mathMapNumeric("relu", x, (n) => n > 0 ? n : 0);
  }

  function mathSigmoid(x) {
    if (arguments.length !== 1) {
      throw new Error("sigmoid() expects 1 argument: (x)");
    }
    return mathMapNumeric("sigmoid", x, mathSigmoidScalar);
  }

  function mathTanh(x) {
    if (arguments.length !== 1) {
      throw new Error("tanh() expects 1 argument: (x)");
    }
    return mathMapNumeric("tanh", x, Math.tanh);
  }

  function mathMse(pred, target) {
    if (arguments.length !== 2) {
      throw new Error("mse() expects 2 arguments: (pred, target)");
    }
    if (!Array.isArray(pred) && !Array.isArray(target)) {
      const d = neuralAsNumeric("mse", pred) - neuralAsNumeric("mse", target);
      return d * d;
    }
    if (neuralIsMatrix(pred) || neuralIsMatrix(target)) {
      const a = neuralRequireMatrix("mse", pred, "first");
      const b = neuralRequireMatrix("mse", target, "second");
      if (a.length === 0 || a.length !== b.length || a[0].length === 0) {
        throw new Error("mse() expects two non-empty numeric matrices of the same shape");
      }
      let sum = 0;
      let cells = 0;
      for (let row = 0; row < a.length; row++) {
        if (a[row].length !== b[row].length) {
          throw new Error("mse() expects two non-empty numeric matrices of the same shape");
        }
        for (let col = 0; col < a[row].length; col++) {
          const d = a[row][col] - b[row][col];
          sum += d * d;
          cells++;
        }
      }
      if (cells === 0) throw new Error("mse() expects two non-empty numeric matrices of the same shape");
      return sum / cells;
    }
    const a = neuralRequireVector("mse", pred, "first");
    const b = neuralRequireVector("mse", target, "second");
    if (a.length === 0 || b.length === 0 || a.length !== b.length) {
      throw new Error("mse() expects two non-empty numeric vectors of the same length");
    }
    let sum = 0;
    for (let i = 0; i < a.length; i++) {
      const d = a[i] - b[i];
      sum += d * d;
    }
    return sum / a.length;
  }

  function cloneAnnealState(value) {
    if (Array.isArray(value)) {
      return value.map(cloneAnnealState);
    }
    if (isObject(value)) {
      const copy = {};
      const keys = Object.keys(value);
      for (let i = 0; i < keys.length; i++) {
        copy[keys[i]] = cloneAnnealState(value[keys[i]]);
      }
      return markDict(copy);
    }
    return value;
  }

  function requireAnnealFunction(value, role) {
    if (typeof value !== "function") {
      throw new Error("anneal() " + role + " must be a function");
    }
    return value;
  }

  function annealAsNumber(value, message) {
    const n = coerceToFloat(value);
    if (!Number.isFinite(n)) {
      throw new Error(message);
    }
    return n;
  }

  function mathAnneal(initial, cost, neighbor, options) {
    if (arguments.length < 3 || arguments.length > 4) {
      throw new Error("anneal() expects 3-4 arguments: (initial, cost, neighbor, options?)");
    }
    const costFn = requireAnnealFunction(cost, "cost");
    const neighborFn = requireAnnealFunction(neighbor, "neighbor");
    const opts = options && typeof options === "object" && !Array.isArray(options) ? options : {};
    let steps = 1000;
    if (Object.prototype.hasOwnProperty.call(opts, "steps")) {
      steps = coerceToInt(opts.steps);
    }
    if (steps < 0) {
      throw new Error("anneal() steps must be >= 0");
    }
    let temp = 1.0;
    if (Object.prototype.hasOwnProperty.call(opts, "temp")) {
      temp = annealAsNumber(opts.temp, "anneal() temp must be a number");
    } else if (Object.prototype.hasOwnProperty.call(opts, "temperature")) {
      temp = annealAsNumber(opts.temperature, "anneal() temp must be a number");
    }
    if (!Number.isFinite(temp) || temp < 0) {
      throw new Error("anneal() temp must be a finite number >= 0");
    }
    let coolingFactor = 0.995;
    let scheduleFn = null;
    if (typeof opts.schedule === "function") {
      scheduleFn = opts.schedule;
    }
    if (Object.prototype.hasOwnProperty.call(opts, "cooling")) {
      if (typeof opts.cooling === "function") {
        if (scheduleFn == null) scheduleFn = opts.cooling;
      } else {
        coolingFactor = annealAsNumber(opts.cooling, "anneal() cooling must be a number or a function");
      }
    }
    const maximize = Object.prototype.hasOwnProperty.call(opts, "maximize") ? isTruthy(opts.maximize) : false;
    const copy = Object.prototype.hasOwnProperty.call(opts, "copy") ? isTruthy(opts.copy) : true;
    let current = copy ? cloneAnnealState(initial) : initial;
    let currentCost = annealAsNumber(costFn(current), "anneal() cost must return a finite number");
    let best = copy ? cloneAnnealState(current) : current;
    let bestCost = currentCost;
    for (let step = 0; step < steps; step++) {
      const candidate = neighborFn(copy ? cloneAnnealState(current) : current);
      const candidateCost = annealAsNumber(costFn(candidate), "anneal() cost must return a finite number");
      const delta = maximize ? currentCost - candidateCost : candidateCost - currentCost;
      let accept = delta <= 0;
      if (!accept && temp > 0) {
        accept = nextRandomUnit() < Math.exp(-delta / temp);
      }
      if (accept) {
        current = candidate;
        currentCost = candidateCost;
        const improved = maximize ? currentCost > bestCost : currentCost < bestCost;
        if (improved) {
          best = copy ? cloneAnnealState(current) : current;
          bestCost = currentCost;
        }
      }
      if (scheduleFn) {
        temp = annealAsNumber(scheduleFn(temp), "anneal() cooling/schedule must return a finite number >= 0");
        if (temp < 0) {
          throw new Error("anneal() cooling/schedule must return a finite number >= 0");
        }
      } else {
        temp = temp * coolingFactor;
      }
    }
    return markDict({
      state: best,
      cost: bestCost,
      steps: steps
    });
  }

  const NN_ACTIVATIONS = "relu, leakyRelu, elu, gelu, silu, softplus, sigmoid, tanh, or linear";
  const NN_GELU_K = 0.7978845608028654;
  const NN_GELU_C = 0.044715;

  function nnArity(name, length, min, max, signature) {
    if (length < min || length > max) {
      const suffix = signature ? ": (" + signature + ")" : "";
      let count;
      if (min === max) {
        const plural = min === 1 ? "argument" : "arguments";
        count = min + " " + plural;
      } else {
        count = min + "-" + max + " arguments";
      }
      throw new Error(name + "() expects " + count + suffix);
    }
  }

  function nnAlpha(name, supplied, value, fallback) {
    return supplied ? neuralAsNumeric(name, value) : fallback;
  }

  function nnSoftplusScalar(x) {
    if (x > 20) return x;
    if (x < -20) return Math.exp(x);
    return Math.log(1 + Math.exp(x));
  }

  function nnGeluScalar(x) {
    const inner = NN_GELU_K * (x + NN_GELU_C * x * x * x);
    return 0.5 * x * (1 + Math.tanh(inner));
  }

  function nnDGeluScalar(x) {
    const inner = NN_GELU_K * (x + NN_GELU_C * x * x * x);
    const tanh = Math.tanh(inner);
    const dInner = NN_GELU_K * (1 + 3 * NN_GELU_C * x * x);
    return 0.5 * (1 + tanh) + 0.5 * x * (1 - tanh * tanh) * dInner;
  }

  function nnDSiluScalar(x) {
    const s = mathSigmoidScalar(x);
    return s * (1 + x * (1 - s));
  }

  function nnLeakyRelu(x, alpha) {
    nnArity("leakyRelu", arguments.length, 1, 2, "x, alpha?");
    const a = nnAlpha("leakyRelu", arguments.length >= 2, alpha, 0.01);
    return mathMapNumeric("leakyRelu", x, (n) => n > 0 ? n : a * n);
  }

  function nnElu(x, alpha) {
    nnArity("elu", arguments.length, 1, 2, "x, alpha?");
    const a = nnAlpha("elu", arguments.length >= 2, alpha, 1);
    return mathMapNumeric("elu", x, (n) => n > 0 ? n : a * (Math.exp(n) - 1));
  }

  function nnGelu(x) {
    nnArity("gelu", arguments.length, 1, 1, "x");
    return mathMapNumeric("gelu", x, nnGeluScalar);
  }

  function nnSilu(x) {
    nnArity("silu", arguments.length, 1, 1, "x");
    return mathMapNumeric("silu", x, (n) => n * mathSigmoidScalar(n));
  }

  function nnSoftplus(x) {
    nnArity("softplus", arguments.length, 1, 1, "x");
    return mathMapNumeric("softplus", x, nnSoftplusScalar);
  }

  function nnDRelu(x) {
    nnArity("dRelu", arguments.length, 1, 1, "x");
    return mathMapNumeric("dRelu", x, (n) => n > 0 ? 1 : 0);
  }

  function nnDLeakyRelu(x, alpha) {
    nnArity("dLeakyRelu", arguments.length, 1, 2, "x, alpha?");
    const a = nnAlpha("dLeakyRelu", arguments.length >= 2, alpha, 0.01);
    return mathMapNumeric("dLeakyRelu", x, (n) => n > 0 ? 1 : a);
  }

  function nnDElu(x, alpha) {
    nnArity("dElu", arguments.length, 1, 2, "x, alpha?");
    const a = nnAlpha("dElu", arguments.length >= 2, alpha, 1);
    return mathMapNumeric("dElu", x, (n) => n > 0 ? 1 : a * Math.exp(n));
  }

  function nnDGelu(x) {
    nnArity("dGelu", arguments.length, 1, 1, "x");
    return mathMapNumeric("dGelu", x, nnDGeluScalar);
  }

  function nnDSilu(x) {
    nnArity("dSilu", arguments.length, 1, 1, "x");
    return mathMapNumeric("dSilu", x, nnDSiluScalar);
  }

  function nnDSoftplus(x) {
    nnArity("dSoftplus", arguments.length, 1, 1, "x");
    return mathMapNumeric("dSoftplus", x, mathSigmoidScalar);
  }

  function nnDSigmoid(x) {
    nnArity("dSigmoid", arguments.length, 1, 1, "x");
    return mathMapNumeric("dSigmoid", x, (n) => {
      const s = mathSigmoidScalar(n);
      return s * (1 - s);
    });
  }

  function nnDTanh(x) {
    nnArity("dTanh", arguments.length, 1, 1, "x");
    return mathMapNumeric("dTanh", x, (n) => {
      const t = Math.tanh(n);
      return 1 - t * t;
    });
  }

  function nnNormalizeActivation(name, activation) {
    if (activation === undefined || activation === null || activation === "linear") return null;
    if (activation === "relu" || activation === "leakyRelu" || activation === "elu" || activation === "gelu" ||
        activation === "silu" || activation === "softplus" || activation === "sigmoid" || activation === "tanh") {
      return activation;
    }
    throw new Error(name + "() unknown activation '" + activation + "'; expected " + NN_ACTIVATIONS);
  }

  function nnApplyActivation(activation, x) {
    if (activation == null) return x;
    if (activation === "relu") return x > 0 ? x : 0;
    if (activation === "leakyRelu") return x > 0 ? x : 0.01 * x;
    if (activation === "elu") return x > 0 ? x : (Math.exp(x) - 1);
    if (activation === "gelu") return nnGeluScalar(x);
    if (activation === "silu") return x * mathSigmoidScalar(x);
    if (activation === "softplus") return nnSoftplusScalar(x);
    if (activation === "sigmoid") return mathSigmoidScalar(x);
    if (activation === "tanh") return Math.tanh(x);
    throw new Error("dense() unknown activation '" + activation + "'");
  }

  function nnApplyDerivative(activation, x) {
    if (activation == null) return 1;
    if (activation === "relu") return x > 0 ? 1 : 0;
    if (activation === "leakyRelu") return x > 0 ? 1 : 0.01;
    if (activation === "elu") return x > 0 ? 1 : Math.exp(x);
    if (activation === "gelu") return nnDGeluScalar(x);
    if (activation === "silu") return nnDSiluScalar(x);
    if (activation === "softplus") return mathSigmoidScalar(x);
    if (activation === "sigmoid") {
      const s = mathSigmoidScalar(x);
      return s * (1 - s);
    }
    if (activation === "tanh") {
      const t = Math.tanh(x);
      return 1 - t * t;
    }
    throw new Error("denseBackward() unknown activation '" + activation + "'");
  }

  function nnResolveBias(name, biasValue, outFeatures) {
    if (biasValue == null) {
      const zeros = [];
      for (let j = 0; j < outFeatures; j++) zeros.push(0);
      return zeros;
    }
    const bias = neuralRequireVector(name, biasValue, "bias");
    if (bias.length !== outFeatures) {
      throw new Error(name + "() bias length must match the output size");
    }
    return bias;
  }

  function nnDense(x, weights, bias, activation) {
    nnArity("dense", arguments.length, 2, 4, "x, weights, bias?, activation?");
    let biasValue = null;
    let activationValue = null;
    if (arguments.length >= 3) {
      if (typeof bias === "string") {
        if (arguments.length > 3) throw new Error("dense() activation is the last argument");
        activationValue = bias;
      } else {
        biasValue = bias;
        if (arguments.length === 4) {
          if (typeof activation !== "string") throw new Error("dense() activation must be a string");
          activationValue = activation;
        }
      }
    }
    const act = nnNormalizeActivation("dense", activationValue);
    const w = neuralRequireMatrix("dense", weights, "weights");
    const b = nnResolveBias("dense", biasValue, w[0].length);
    if (neuralIsMatrix(x)) {
      const batch = neuralRequireMatrix("dense", x, "x");
      if (batch[0].length !== w.length) throw new Error("dense() inner dimensions must match");
      const pre = neuralGemmRows(batch, w, b);
      const out = [];
      for (let row = 0; row < pre.length; row++) {
        const outRow = [];
        for (let j = 0; j < pre[row].length; j++) outRow.push(nnApplyActivation(act, pre[row][j]));
        out.push(outRow);
      }
      return markDict({ pre: pre, out: out });
    }
    const vector = neuralRequireVector("dense", x, "x");
    if (vector.length === 0) throw new Error("dense() expects non-empty input");
    if (vector.length !== w.length) throw new Error("dense() inner dimensions must match");
    const pre = neuralGemmRows([vector], w, b)[0];
    const out = [];
    for (let j = 0; j < pre.length; j++) out.push(nnApplyActivation(act, pre[j]));
    return markDict({ pre: pre, out: out });
  }

  function nnDenseBackward(x, weights, upstream, activation, pre) {
    nnArity("denseBackward", arguments.length, 3, 5, "x, weights, upstream, activation?, pre?");
    let activationValue = null;
    let preValue = null;
    if (arguments.length >= 4) {
      if (typeof activation !== "string") throw new Error("denseBackward() activation must be a string");
      activationValue = activation;
      if (arguments.length === 5) preValue = pre;
    }
    const act = nnNormalizeActivation("denseBackward", activationValue);
    if (act != null && preValue == null) {
      throw new Error("denseBackward() pre is required when activation is not linear");
    }
    const w = neuralRequireMatrix("denseBackward", weights, "weights");
    const outFeatures = w[0].length;
    if (neuralIsMatrix(x)) {
      const batch = neuralRequireMatrix("denseBackward", x, "x");
      if (batch[0].length !== w.length) throw new Error("denseBackward() inner dimensions must match");
      const up = neuralRequireMatrix("denseBackward", upstream, "upstream");
      if (up.length !== batch.length || up[0].length !== outFeatures) {
        throw new Error("denseBackward() upstream shape must match the layer output");
      }
      const preMatrix = preValue == null ? up : neuralRequireMatrix("denseBackward", preValue, "pre");
      if (preValue != null && (preMatrix.length !== up.length || preMatrix[0].length !== up[0].length)) {
        throw new Error("denseBackward() pre shape must match upstream");
      }
      const dZ = [];
      for (let row = 0; row < up.length; row++) {
        const dzRow = [];
        for (let j = 0; j < outFeatures; j++) {
          dzRow.push(up[row][j] * nnApplyDerivative(act, preMatrix[row][j]));
        }
        dZ.push(dzRow);
      }
      const dW = [];
      for (let i = 0; i < w.length; i++) {
        const row = [];
        for (let j = 0; j < outFeatures; j++) {
          let sum = 0;
          for (let b = 0; b < batch.length; b++) sum += batch[b][i] * dZ[b][j];
          row.push(sum);
        }
        dW.push(row);
      }
      const dBias = [];
      for (let j = 0; j < outFeatures; j++) {
        let sum = 0;
        for (let b = 0; b < batch.length; b++) sum += dZ[b][j];
        dBias.push(sum);
      }
      const dInput = [];
      for (let b = 0; b < batch.length; b++) {
        const row = [];
        for (let i = 0; i < w.length; i++) {
          let sum = 0;
          for (let j = 0; j < outFeatures; j++) sum += dZ[b][j] * w[i][j];
          row.push(sum);
        }
        dInput.push(row);
      }
      return markDict({ dInput: dInput, dWeights: dW, dBias: dBias });
    }
    const vector = neuralRequireVector("denseBackward", x, "x");
    if (vector.length === 0) throw new Error("denseBackward() expects non-empty input");
    if (vector.length !== w.length) throw new Error("denseBackward() inner dimensions must match");
    const up = neuralRequireVector("denseBackward", upstream, "upstream");
    if (up.length !== outFeatures) throw new Error("denseBackward() upstream shape must match the layer output");
    const preRow = preValue == null ? up : neuralRequireVector("denseBackward", preValue, "pre");
    if (preValue != null && preRow.length !== up.length) {
      throw new Error("denseBackward() pre shape must match upstream");
    }
    const dZ = [];
    for (let j = 0; j < outFeatures; j++) dZ.push(up[j] * nnApplyDerivative(act, preRow[j]));
    const dW = [];
    for (let i = 0; i < w.length; i++) {
      const row = [];
      for (let j = 0; j < outFeatures; j++) row.push(vector[i] * dZ[j]);
      dW.push(row);
    }
    const dInput = [];
    for (let i = 0; i < w.length; i++) {
      let sum = 0;
      for (let j = 0; j < outFeatures; j++) sum += dZ[j] * w[i][j];
      dInput.push(sum);
    }
    return markDict({ dInput: dInput, dWeights: dW, dBias: dZ });
  }

  function nnMseGrad(pred, target) {
    nnArity("mseGrad", arguments.length, 2, 2, "pred, target");
    if (!Array.isArray(pred) && !Array.isArray(target)) {
      return neuralAsNumeric("mseGrad", pred) - neuralAsNumeric("mseGrad", target);
    }
    if (neuralIsMatrix(pred) || neuralIsMatrix(target)) {
      const a = neuralRequireMatrix("mseGrad", pred, "pred");
      const b = neuralRequireMatrix("mseGrad", target, "target");
      if (a.length !== b.length || a[0].length !== b[0].length) {
        throw new Error("mseGrad() expects pred and target with the same shape");
      }
      const grad = [];
      for (let i = 0; i < a.length; i++) {
        if (a[i].length !== b[i].length) throw new Error("mseGrad() expects pred and target with the same shape");
        const row = [];
        for (let j = 0; j < a[i].length; j++) row.push(a[i][j] - b[i][j]);
        grad.push(row);
      }
      return grad;
    }
    const a = neuralRequireVector("mseGrad", pred, "pred");
    const b = neuralRequireVector("mseGrad", target, "target");
    if (a.length === 0 || a.length !== b.length) {
      throw new Error("mseGrad() expects pred and target with the same shape");
    }
    const grad = [];
    for (let i = 0; i < a.length; i++) grad.push(a[i] - b[i]);
    return grad;
  }

  function nnSoftmax(array, temperature) {
    nnArity("softmax", arguments.length, 1, 2, "array, temperature?");
    if (!Array.isArray(array) || array.length === 0 || Array.isArray(array[0])) {
      throw new Error("softmax() expects a non-empty array");
    }
    let temp = 1;
    if (arguments.length === 2) temp = neuralAsNumeric("softmax", temperature);
    if (!(temp > 0)) throw new Error("softmax() temperature must be > 0");
    let maxVal = neuralAsNumeric("softmax", array[0]) / temp;
    for (let i = 1; i < array.length; i++) {
      const scaled = neuralAsNumeric("softmax", array[i]) / temp;
      if (scaled > maxVal) maxVal = scaled;
    }
    const exps = [];
    let sumExp = 0;
    for (let i = 0; i < array.length; i++) {
      const e = Math.exp(neuralAsNumeric("softmax", array[i]) / temp - maxVal);
      exps.push(e);
      sumExp += e;
    }
    const probs = [];
    for (let i = 0; i < exps.length; i++) probs.push(exps[i] / sumExp);
    return probs;
  }

  function nnCrossEntropyFromLogits(logits, targetIndex) {
    nnArity("crossEntropyFromLogits", arguments.length, 2, 2, "logits, targetIndex");
    if (!Array.isArray(logits) || logits.length === 0) {
      throw new Error("crossEntropyFromLogits() expects non-empty logits");
    }
    const index = neuralAsNumeric("crossEntropyFromLogits", targetIndex);
    if (!Number.isInteger(index)) {
      throw new Error("crossEntropyFromLogits() expects integer targetIndex");
    }
    if (index < 0 || index >= logits.length) {
      throw new Error("crossEntropyFromLogits() targetIndex out of range");
    }
    let maxVal = neuralAsNumeric("crossEntropyFromLogits", logits[0]);
    for (let i = 1; i < logits.length; i++) {
      const v = neuralAsNumeric("crossEntropyFromLogits", logits[i]);
      if (v > maxVal) maxVal = v;
    }
    let sumExp = 0;
    for (let i = 0; i < logits.length; i++) {
      sumExp += Math.exp(neuralAsNumeric("crossEntropyFromLogits", logits[i]) - maxVal);
    }
    return maxVal + Math.log(sumExp) - neuralAsNumeric("crossEntropyFromLogits", logits[index]);
  }

  function nnSoftmaxGrad(logits, target) {
    nnArity("softmaxGrad", arguments.length, 2, 2, "logits, target");
    const probs = nnSoftmax(logits);
    if (Array.isArray(target)) {
      const t = neuralRequireVector("softmaxGrad", target, "target");
      if (t.length !== probs.length) throw new Error("softmaxGrad() target length must match logits");
      const grad = [];
      for (let i = 0; i < probs.length; i++) grad.push(probs[i] - t[i]);
      return grad;
    }
    const index = neuralAsNumeric("softmaxGrad", target);
    if (!Number.isInteger(index)) throw new Error("softmaxGrad() target must be a class index or a numeric vector");
    if (index < 0 || index >= probs.length) throw new Error("softmaxGrad() target index out of range");
    const grad = [];
    for (let i = 0; i < probs.length; i++) grad.push(i === index ? probs[i] - 1 : probs[i]);
    return grad;
  }

  function mathRsqrt(value) {
    if (arguments.length !== 1) {
      throw new Error("rsqrt() expects 1 argument");
    }
    return 1 / Math.sqrt(neuralAsNumeric("rsqrt", value));
  }

  function mathRandn(std, mean) {
    if (arguments.length > 2) {
      throw new Error("randn() expects 0-2 arguments: (std?, mean?)");
    }
    const deviation = arguments.length >= 1 ? neuralAsNumeric("randn", std) : 1;
    const center = arguments.length === 2 ? neuralAsNumeric("randn", mean) : 0;
    // Box-Muller, same shared generator as random / seed.
    const u1 = Math.max(nextRandomUnit(), 1e-12);
    const u2 = nextRandomUnit();
    const z0 = Math.sqrt(-2 * Math.log(u1)) * Math.cos(2 * Math.PI * u2);
    return center + z0 * deviation;
  }

  function mathExtremeIndex(name, array, preferGreater) {
    if (!Array.isArray(array)) {
      throw new Error(name + "() expects an array argument");
    }
    if (array.length === 0) {
      throw new Error(name + "() expects a non-empty array");
    }
    let bestIdx = 0;
    let bestVal = neuralAsNumeric(name, array[0]);
    for (let i = 1; i < array.length; i++) {
      const v = neuralAsNumeric(name, array[i]);
      if (preferGreater ? v > bestVal : v < bestVal) {
        bestVal = v;
        bestIdx = i;
      }
    }
    return bestIdx;
  }

  function mathArgmax(array) {
    if (arguments.length !== 1) {
      throw new Error("argmax() expects 1 argument: (array)");
    }
    return mathExtremeIndex("argmax", array, true);
  }

  function mathArgmin(array) {
    if (arguments.length !== 1) {
      throw new Error("argmin() expects 1 argument: (array)");
    }
    return mathExtremeIndex("argmin", array, false);
  }

  function mathLogSumExp(array) {
    if (arguments.length !== 1) {
      throw new Error("logSumExp() expects 1 argument: (array)");
    }
    if (!Array.isArray(array)) {
      throw new Error("logSumExp() expects an array argument");
    }
    if (array.length === 0) {
      throw new Error("logSumExp() expects a non-empty array");
    }
    let maxVal = neuralAsNumeric("logSumExp", array[0]);
    for (let i = 1; i < array.length; i++) {
      const v = neuralAsNumeric("logSumExp", array[i]);
      if (v > maxVal) maxVal = v;
    }
    let sumExp = 0;
    for (let i = 0; i < array.length; i++) {
      sumExp += Math.exp(neuralAsNumeric("logSumExp", array[i]) - maxVal);
    }
    return maxVal + Math.log(sumExp);
  }

  function mathRandomChoiceWeighted(weights) {
    if (arguments.length !== 1) {
      throw new Error("randomChoiceWeighted() expects 1 argument: (weights)");
    }
    if (!Array.isArray(weights)) {
      throw new Error("randomChoiceWeighted() expects an array argument");
    }
    if (weights.length === 0) {
      throw new Error("randomChoiceWeighted() expects a non-empty array");
    }
    const values = [];
    let total = 0;
    for (let i = 0; i < weights.length; i++) {
      const w = neuralAsNumeric("randomChoiceWeighted", weights[i]);
      if (w < 0) {
        throw new Error("randomChoiceWeighted() weights must be >= 0");
      }
      values.push(w);
      total += w;
    }
    if (!(total > 0)) {
      throw new Error("randomChoiceWeighted() sum of weights must be > 0");
    }
    let r = nextRandomUnit() * total;
    let cumulative = 0;
    for (let i = 0; i < values.length; i++) {
      cumulative += values[i];
      if (r <= cumulative) return i;
    }
    return values.length - 1;
  }

  const mathStdLib = {
    abs: mathAbs,
    sum: mathSum,
    average: mathAverage,
    max: mathMax,
    min: mathMin,
    pow: (a, b) => Math.pow(coerceToFloat(a), coerceToFloat(b)),
    sqrt: (value) => Math.sqrt(coerceToFloat(value)),
    floor: (value) => Math.floor(coerceToFloat(value)),
    ceil: (value) => Math.ceil(coerceToFloat(value)),
    round: roundBuiltin,
    trunc: (value) => Math.trunc(coerceToFloat(value)),
    sign: (value) => Math.sign(coerceToFloat(value)),
    exp: (value) => Math.exp(coerceToFloat(value)),
    log: (value) => Math.log(coerceToFloat(value)),
    log10: (value) => Math.log10(coerceToFloat(value)),
    log2: (value) => Math.log2(coerceToFloat(value)),
    sin: (value) => Math.sin(coerceToFloat(value)),
    cos: (value) => Math.cos(coerceToFloat(value)),
    tan: (value) => Math.tan(coerceToFloat(value)),
    asin: (value) => Math.asin(coerceToFloat(value)),
    acos: (value) => Math.acos(coerceToFloat(value)),
    atan: (value) => Math.atan(coerceToFloat(value)),
    atan2: (y, x) => Math.atan2(coerceToFloat(y), coerceToFloat(x)),
    // sqrt(x*x + y*y) like the interpreter (Math.hypot rounds differently).
    hypot: (a, b) => {
      const x = coerceToFloat(a);
      const y = coerceToFloat(b);
      return Math.sqrt(x * x + y * y);
    },
    clamp: mathClamp,
    degToRad: (value) => coerceToFloat(value) * Math.PI / 180,
    radToDeg: (value) => coerceToFloat(value) * 180 / Math.PI,
    zeros: mathZeros,
    rsqrt: mathRsqrt,
    randn: mathRandn,
    argmax: mathArgmax,
    argmin: mathArgmin,
    logSumExp: mathLogSumExp,
    softmax: nnSoftmax,
    dot: mathDot,
    matmul: mathMatMul,
    transpose: mathTranspose,
    sigmoid: mathSigmoid,
    tanh: mathTanh,
    randomChoiceWeighted: mathRandomChoiceWeighted,
    random: randomBuiltin,
    randomInt: randomIntBuiltin,
    randomFloat: randomFloatBuiltin,
    seed: seedBuiltin,
    anneal: mathAnneal
  };

  const NN_DENSE_ACTIVATIONS = ["relu", "leakyRelu", "elu", "gelu", "silu", "softplus", "sigmoid", "tanh", "linear"];

  function nnRequirePositiveInt(name, value, which) {
    if (typeof value !== "number" || !Number.isFinite(value) || Math.floor(value) !== value) {
      throw new Error(name + "() " + which + " must be an integer");
    }
    if (value <= 0) throw new Error(name + "() " + which + " must be > 0");
    return value;
  }

  function nnRequireFinite(name, value, which) {
    const number = neuralAsNumeric(name, value);
    if (!Number.isFinite(number)) throw new Error(name + "() " + which + " must be finite");
    return number;
  }

  function nnApplySgdVector(values, grad, learningRate) {
    for (let i = 0; i < values.length; i++) {
      values[i] = values[i] - learningRate * grad[i];
    }
  }

  function nnApplySgdMatrix(weights, grad, learningRate) {
    for (let i = 0; i < weights.length; i++) {
      nnApplySgdVector(weights[i], grad[i], learningRate);
    }
  }

  function Dense(inFeatures, outFeatures, activation, scale) {
    const argc = arguments.length;
    if (argc < 2 || argc > 4) {
      throw new Error("Dense() expects 2 to 4 arguments: (inFeatures, outFeatures, activation?, scale?)");
    }
    this.inFeatures = nnRequirePositiveInt("Dense", inFeatures, "inFeatures");
    this.outFeatures = nnRequirePositiveInt("Dense", outFeatures, "outFeatures");
    this.activation = "linear";
    if (argc >= 3) {
      if (typeof activation !== "string" || NN_DENSE_ACTIVATIONS.indexOf(activation) < 0) {
        throw new Error("Dense() unknown activation '" + activation + "'");
      }
      this.activation = activation;
    }
    let width = 1 / Math.sqrt(this.inFeatures);
    if (argc === 4) {
      width = nnRequireFinite("Dense", scale, "scale");
      if (width < 0) throw new Error("Dense() scale must be >= 0");
    }
    const weights = [];
    for (let i = 0; i < this.inFeatures; i++) {
      const row = [];
      for (let j = 0; j < this.outFeatures; j++) row.push(randomFloatBuiltin(-width, width));
      weights.push(row);
    }
    const bias = [];
    for (let j = 0; j < this.outFeatures; j++) bias.push(randomFloatBuiltin(-width, width));
    this.weights = weights;
    this.bias = bias;
    this._lastInput = null;
    this._pre = null;
    this._dWeights = null;
    this._dBias = null;
  }

  Dense.prototype.forward = function (x) {
    if (arguments.length !== 1) throw new Error("Dense.forward() expects 1 argument: (x)");
    const result = this.activation === "linear"
      ? nnDense(x, this.weights, this.bias)
      : nnDense(x, this.weights, this.bias, this.activation);
    this._lastInput = x;
    this._pre = result.pre;
    return result.out;
  };

  Dense.prototype.backward = function (upstream) {
    if (arguments.length !== 1) throw new Error("Dense.backward() expects 1 argument: (upstream)");
    if (this._lastInput == null || this._pre == null) {
      throw new Error("Dense.backward() requires forward() first");
    }
    const result = this.activation === "linear"
      ? nnDenseBackward(this._lastInput, this.weights, upstream)
      : nnDenseBackward(this._lastInput, this.weights, upstream, this.activation, this._pre);
    this._dWeights = result.dWeights;
    this._dBias = result.dBias;
    return result.dInput;
  };

  Dense.prototype.sgd = function (learningRate) {
    if (arguments.length !== 1) throw new Error("Dense.sgd() expects 1 argument: (lr)");
    if (this._dWeights == null || this._dBias == null) {
      throw new Error("Dense.sgd() requires backward() first");
    }
    const step = nnRequireFinite("Dense.sgd", learningRate, "lr");
    nnApplySgdMatrix(this.weights, this._dWeights, step);
    nnApplySgdVector(this.bias, this._dBias, step);
    return null;
  };

  function Sequential(layers) {
    if (arguments.length !== 1 || !Array.isArray(layers) || layers.length === 0) {
      throw new Error("Sequential() expects 1 argument: (layers)");
    }
    for (let i = 0; i < layers.length; i++) {
      if (layers[i] == null || typeof layers[i].forward !== "function") {
        throw new Error("Sequential() layer must have a forward() method");
      }
    }
    this.layers = layers;
  }

  Sequential.prototype.forward = function (x) {
    if (arguments.length !== 1) throw new Error("Sequential.forward() expects 1 argument: (x)");
    let current = x;
    for (let i = 0; i < this.layers.length; i++) current = this.layers[i].forward(current);
    return current;
  };

  Sequential.prototype.backward = function (upstream) {
    if (arguments.length !== 1) throw new Error("Sequential.backward() expects 1 argument: (upstream)");
    let grad = upstream;
    for (let i = this.layers.length - 1; i >= 0; i--) grad = this.layers[i].backward(grad);
    return grad;
  };

  Sequential.prototype.sgd = function (learningRate) {
    if (arguments.length !== 1) throw new Error("Sequential.sgd() expects 1 argument: (lr)");
    for (let i = 0; i < this.layers.length; i++) {
      if (typeof this.layers[i].sgd === "function") this.layers[i].sgd(learningRate);
    }
    return null;
  };

  Sequential.prototype.train = function () {
    if (arguments.length !== 0) throw new Error("Sequential.train() expects no arguments");
    nnPropagateMode(this.layers, "train");
    return null;
  };

  Sequential.prototype.eval = function () {
    if (arguments.length !== 0) throw new Error("Sequential.eval() expects no arguments");
    nnPropagateMode(this.layers, "eval");
    return null;
  };

  function nnPropagateMode(layers, method) {
    for (let i = 0; i < layers.length; i++) {
      const child = layers[i];
      if (child != null && typeof child[method] === "function") child[method]();
    }
  }

  function nnShufflePairs(inputs, targets) {
    const left = inputs.slice();
    const right = targets.slice();
    for (let i = left.length - 1; i > 0; i--) {
      const j = randomIntBuiltin(0, i);
      const sample = left[i];
      left[i] = left[j];
      left[j] = sample;
      const target = right[i];
      right[i] = right[j];
      right[j] = target;
    }
    return [left, right];
  }

  function nnFitSampleLoss(loss, output, target) {
    if (loss === "mse") {
      let vector = target;
      if (!Array.isArray(vector)) {
        if (output.length !== 1) throw new Error("Sequential.fit() scalar targets require one output");
        vector = [vector];
      }
      return { loss: mathMse(output, vector), upstream: nnMseGrad(output, vector) };
    }
    return {
      loss: nnCrossEntropyFromLogits(output, target),
      upstream: nnSoftmaxGrad(output, target)
    };
  }

  function nnFitBatchLoss(loss, output, targets, start, count) {
    if (!neuralIsMatrix(output) || output.length !== count) {
      throw new Error("Sequential.fit() batch output must have one row per sample");
    }
    if (loss === "mse") {
      const batchTargets = [];
      for (let i = 0; i < count; i++) {
        let vector = targets[start + i];
        if (!Array.isArray(vector)) {
          if (output[i].length !== 1) throw new Error("Sequential.fit() scalar targets require one output");
          vector = [vector];
        }
        batchTargets.push(vector);
      }
      return { loss: mathMse(output, batchTargets) * count, upstream: nnMseGrad(output, batchTargets) };
    }
    const grads = [];
    let sum = 0;
    for (let i = 0; i < count; i++) {
      sum += nnCrossEntropyFromLogits(output[i], targets[start + i]);
      grads.push(nnSoftmaxGrad(output[i], targets[start + i]));
    }
    return { loss: sum, upstream: grads };
  }

  Sequential.prototype.fit = function (inputs, targets, epochs, learningRate, lossName, batchSize, shuffle) {
    const argc = arguments.length;
    if (argc < 4 || argc > 7) {
      throw new Error("Sequential.fit() expects 4 to 7 arguments: (inputs, targets, epochs, lr, loss?, batchSize?, shuffle?)");
    }
    if (!Array.isArray(inputs) || !Array.isArray(targets) || inputs.length === 0 || inputs.length !== targets.length) {
      throw new Error("Sequential.fit() inputs and targets must be non-empty and the same length");
    }
    const steps = nnRequirePositiveInt("Sequential.fit", epochs, "epochs");
    const rate = nnRequireFinite("Sequential.fit", learningRate, "lr");
    let loss = "mse";
    if (argc >= 5) {
      if (typeof lossName !== "string") throw new Error("Sequential.fit() loss must be a string");
      loss = lossName;
    }
    if (loss !== "mse" && loss !== "crossEntropy") {
      throw new Error("Sequential.fit() loss must be \"mse\" or \"crossEntropy\"");
    }
    const size = argc >= 6 ? nnRequirePositiveInt("Sequential.fit", batchSize, "batchSize") : 1;
    let doShuffle = false;
    if (argc === 7) {
      if (typeof shuffle !== "boolean") throw new Error("Sequential.fit() shuffle must be a boolean");
      doShuffle = shuffle;
    }
    let mean = 0;
    for (let epoch = 0; epoch < steps; epoch++) {
      let epochInputs = inputs;
      let epochTargets = targets;
      if (doShuffle) {
        const order = nnShufflePairs(inputs, targets);
        epochInputs = order[0];
        epochTargets = order[1];
      }
      let total = 0;
      if (size === 1) {
        for (let sample = 0; sample < epochInputs.length; sample++) {
          const output = this.forward(epochInputs[sample]);
          const step = nnFitSampleLoss(loss, output, epochTargets[sample]);
          total += step.loss;
          this.backward(step.upstream);
          this.sgd(rate);
        }
      } else {
        for (let start = 0; start < epochInputs.length; start += size) {
          const count = Math.min(size, epochInputs.length - start);
          const output = this.forward(epochInputs.slice(start, start + count));
          const step = nnFitBatchLoss(loss, output, epochTargets, start, count);
          total += step.loss;
          this.backward(step.upstream);
          this.sgd(rate);
        }
      }
      mean = total / inputs.length;
    }
    return mean;
  };

  function nnCloneDeep(value) {
    if (Array.isArray(value)) {
      const copy = [];
      for (let i = 0; i < value.length; i++) copy.push(nnCloneDeep(value[i]));
      return copy;
    }
    return value;
  }

  function nnShape(name, value) {
    if (!Array.isArray(value)) throw new Error(name + "() output must be an array");
    const dims = [];
    let spine = value;
    while (Array.isArray(spine)) {
      if (spine.length === 0) throw new Error(name + "() output must be non-empty");
      dims.push(spine.length);
      spine = spine[0];
    }
    if (typeof spine !== "number" || !Number.isFinite(spine)) {
      throw new Error(name + "() output must be numeric");
    }
    nnVerifyShape(name, value, dims, 0);
    return dims;
  }

  function nnVerifyShape(name, value, dims, depth) {
    if (depth === dims.length) {
      if (typeof value !== "number" || !Number.isFinite(value)) {
        throw new Error(name + "() output must be rectangular");
      }
      return;
    }
    if (!Array.isArray(value) || value.length !== dims[depth]) {
      throw new Error(name + "() output must be rectangular");
    }
    for (let i = 0; i < value.length; i++) nnVerifyShape(name, value[i], dims, depth + 1);
  }

  function nnAddTensors(name, left, right) {
    const leftArr = Array.isArray(left);
    const rightArr = Array.isArray(right);
    if (leftArr || rightArr) {
      if (!leftArr || !rightArr || left.length !== right.length) {
        throw new Error(name + "() shapes must match");
      }
      const sum = [];
      for (let i = 0; i < left.length; i++) sum.push(nnAddTensors(name, left[i], right[i]));
      return sum;
    }
    if (typeof left !== "number" || typeof right !== "number" || !Number.isFinite(left) || !Number.isFinite(right)) {
      throw new Error(name + "() shapes must match");
    }
    return left + right;
  }

  function Identity() {
    if (arguments.length !== 0) throw new Error("Identity() expects no arguments");
  }

  Identity.prototype.forward = function (x) {
    if (arguments.length !== 1) throw new Error("Identity.forward() expects 1 argument: (x)");
    return x;
  };

  Identity.prototype.backward = function (upstream) {
    if (arguments.length !== 1) throw new Error("Identity.backward() expects 1 argument: (upstream)");
    return upstream;
  };

  function Parallel(branches, merge) {
    if (arguments.length !== 2) {
      throw new Error("Parallel() expects 2 arguments: (branches, merge)");
    }
    if (!Array.isArray(branches)) {
      throw new Error("Parallel() expects an array of layer instances");
    }
    if (branches.length < 2) {
      throw new Error("Parallel() expects at least two branches");
    }
    for (let i = 0; i < branches.length; i++) {
      if (branches[i] == null || typeof branches[i].forward !== "function") {
        throw new Error("Parallel() branch must have a forward() method");
      }
    }
    if (typeof merge !== "string") {
      throw new Error("Parallel() merge must be a string");
    }
    if (merge !== "add" && merge !== "concat") {
      throw new Error("Parallel() merge must be \"add\" or \"concat\"");
    }
    this.branches = branches;
    this.merge = merge;
    this._ready = false;
    this._rank = 0;
    this._batch = 0;
    this._sizes = [];
  }

  Parallel.prototype.forward = function (x) {
    if (arguments.length !== 1) throw new Error("Parallel.forward() expects 1 argument: (x)");
    const outputs = [];
    for (let i = 0; i < this.branches.length; i++) outputs.push(this.branches[i].forward(x));
    if (this.merge === "add") {
      let acc = outputs[0];
      for (let i = 1; i < outputs.length; i++) acc = nnAddTensors("Parallel.forward", acc, outputs[i]);
      this._ready = true;
      this._rank = 0;
      return acc;
    }
    const first = nnShape("Parallel.forward", outputs[0]);
    this._rank = first.length;
    this._batch = first.length === 4 ? first[0] : 0;
    this._sizes = [];
    for (let i = 0; i < outputs.length; i++) {
      const shape = i === 0 ? first : nnShape("Parallel.forward", outputs[i]);
      this._sizes.push(parallelConcatSize("Parallel.forward", first, shape));
    }
    this._ready = true;
    return parallelConcat(outputs, first);
  };

  Parallel.prototype.backward = function (upstream) {
    if (arguments.length !== 1) throw new Error("Parallel.backward() expects 1 argument: (upstream)");
    if (!this._ready) throw new Error("Parallel.backward() requires forward() first");
    const grads = [];
    if (this.merge === "add") {
      for (let i = 0; i < this.branches.length; i++) {
        grads.push(this.branches[i].backward(nnCloneDeep(upstream)));
      }
    } else {
      parallelRequireUpstream(this, upstream);
      for (let i = 0; i < this.branches.length; i++) {
        grads.push(this.branches[i].backward(parallelSlice(this, upstream, i)));
      }
    }
    let sum = grads[0];
    for (let i = 1; i < grads.length; i++) sum = nnAddTensors("Parallel.backward", sum, grads[i]);
    return sum;
  };

  Parallel.prototype.sgd = function (learningRate) {
    if (arguments.length !== 1) throw new Error("Parallel.sgd() expects 1 argument: (lr)");
    const step = nnRequireFinite("Parallel.sgd", learningRate, "lr");
    for (let i = 0; i < this.branches.length; i++) {
      if (typeof this.branches[i].sgd === "function") this.branches[i].sgd(step);
    }
    return null;
  };

  Parallel.prototype.train = function () {
    if (arguments.length !== 0) throw new Error("Parallel.train() expects no arguments");
    nnPropagateMode(this.branches, "train");
    return null;
  };

  Parallel.prototype.eval = function () {
    if (arguments.length !== 0) throw new Error("Parallel.eval() expects no arguments");
    nnPropagateMode(this.branches, "eval");
    return null;
  };

  function parallelConcatSize(name, first, shape) {
    if (shape.length !== first.length) {
      throw new Error(name + "() concat expects a vector or a CHW or NCHW map");
    }
    if (first.length === 1) return shape[0];
    if (first.length === 3) {
      if (shape[1] !== first[1] || shape[2] !== first[2]) {
        throw new Error(name + "() concat maps must share height and width");
      }
      return shape[0];
    }
    if (first.length === 4) {
      if (shape[0] !== first[0] || shape[2] !== first[2] || shape[3] !== first[3]) {
        throw new Error(name + "() concat maps must share batch, height, and width");
      }
      return shape[1];
    }
    throw new Error(name + "() concat expects a vector or a CHW or NCHW map");
  }

  function parallelConcat(outputs, first) {
    if (first.length === 1) {
      const joined = [];
      for (let i = 0; i < outputs.length; i++) {
        for (let j = 0; j < outputs[i].length; j++) joined.push(outputs[i][j]);
      }
      return joined;
    }
    if (first.length === 3) {
      const channels = [];
      for (let i = 0; i < outputs.length; i++) {
        for (let c = 0; c < outputs[i].length; c++) channels.push(nnCloneDeep(outputs[i][c]));
      }
      return channels;
    }
    const batches = [];
    for (let b = 0; b < first[0]; b++) {
      const channels = [];
      for (let i = 0; i < outputs.length; i++) {
        const sample = outputs[i][b];
        for (let c = 0; c < sample.length; c++) channels.push(nnCloneDeep(sample[c]));
      }
      batches.push(channels);
    }
    return batches;
  }

  function parallelRequireUpstream(block, upstream) {
    let total = 0;
    for (let i = 0; i < block._sizes.length; i++) total += block._sizes[i];
    if (block._rank === 1 || block._rank === 3) {
      if (!Array.isArray(upstream) || upstream.length !== total) {
        throw new Error("Parallel.backward() upstream length must match the forward output");
      }
      return;
    }
    if (!Array.isArray(upstream) || upstream.length !== block._batch) {
      throw new Error("Parallel.backward() upstream length must match the forward output");
    }
    for (let b = 0; b < upstream.length; b++) {
      if (!Array.isArray(upstream[b]) || upstream[b].length !== total) {
        throw new Error("Parallel.backward() upstream length must match the forward output");
      }
    }
  }

  function parallelSlice(block, upstream, branchIndex) {
    let start = 0;
    for (let i = 0; i < branchIndex; i++) start += block._sizes[i];
    const count = block._sizes[branchIndex];
    if (block._rank === 1 || block._rank === 3) {
      return nnCloneDeep(upstream.slice(start, start + count));
    }
    const result = [];
    for (let b = 0; b < upstream.length; b++) {
      result.push(upstream[b].slice(start, start + count));
    }
    return nnCloneDeep(result);
  }

  function nnSequential(layers) {
    nnArity("sequential", arguments.length, 1, 1, "layers");
    if (!Array.isArray(layers) || layers.length === 0) {
      throw new Error("sequential() expects an array of [in, out, activation?, scale?]");
    }
    const built = [];
    for (let i = 0; i < layers.length; i++) {
      const row = layers[i];
      if (!Array.isArray(row) || row.length < 2 || row.length > 4) {
        throw new Error("sequential() expects an array of [in, out, activation?, scale?]");
      }
      if (row.length === 2) built.push(new Dense(row[0], row[1]));
      else if (row.length === 3) built.push(new Dense(row[0], row[1], row[2]));
      else built.push(new Dense(row[0], row[1], row[2], row[3]));
    }
    return new Sequential(built);
  }

  const nnStdLib = {
    relu: mathRelu,
    sigmoid: mathSigmoid,
    tanh: mathTanh,
    mse: mathMse,
    softmax: nnSoftmax,
    crossEntropyFromLogits: nnCrossEntropyFromLogits,
    leakyRelu: nnLeakyRelu,
    elu: nnElu,
    gelu: nnGelu,
    silu: nnSilu,
    softplus: nnSoftplus,
    dRelu: nnDRelu,
    dLeakyRelu: nnDLeakyRelu,
    dElu: nnDElu,
    dGelu: nnDGelu,
    dSilu: nnDSilu,
    dSoftplus: nnDSoftplus,
    dSigmoid: nnDSigmoid,
    dTanh: nnDTanh,
    dense: nnDense,
    denseBackward: nnDenseBackward,
    mseGrad: nnMseGrad,
    softmaxGrad: nnSoftmaxGrad,
    sequential: nnSequential
  };

  // ---- Pure stdlib, aligned with the interpreter (BuiltInFunctions.Strings / Encoding /
  // Arrays / Conversion). Exceptions are listed in docs/spec/backend-capability-matrix.md.

  // .NET char.IsWhiteSpace / Regex \s: Unicode separators, \t-\r and U+0085 (not U+FEFF).
  const DOTNET_SPACE_CLASS = "[\\t\\n\\v\\f\\r\\x85\\p{Z}]";
  const dotnetSpaceRun = new RegExp(DOTNET_SPACE_CLASS + "+", "gu");
  const dotnetTrimEdges = new RegExp("^" + DOTNET_SPACE_CLASS + "+|" + DOTNET_SPACE_CLASS + "+$", "gu");
  const dotnetSpaceChar = new RegExp("^" + DOTNET_SPACE_CLASS + "$", "u");
  const letterOrDigitChar = /^[\p{L}\p{Nd}]$/u;
  const asciiOnly = /^[\x00-\x7f]*$/;

  function dotnetTrim(text) {
    return text.replace(dotnetTrimEdges, "");
  }

  // .NET maps case one character at a time: "ß" stays "ß" (JavaScript gives "SS") and a
  // final sigma lowers to "σ". Keep any character whose JavaScript mapping changes length.
  function mapCaseSimple(text, upper) {
    if (asciiOnly.test(text)) return upper ? text.toUpperCase() : text.toLowerCase();
    let out = "";
    for (const ch of text) {
      const mapped = upper ? ch.toUpperCase() : ch.toLowerCase();
      out += mapped.length === ch.length ? mapped : ch;
    }
    return out;
  }

  function strUpper(value) { return mapCaseSimple(coerceToString(value), true); }
  function strTrim(value) { return dotnetTrim(coerceToString(value)); }

  function requireStringArg(name, value, signature) {
    if (typeof value !== "string") {
      throw new Error(name + "() expects " + signature);
    }
    return value;
  }

  // split(text) splits on space/tab/CR/LF and drops empties; a separator with ( [ * + ? \
  // is a regex whose empty pieces are dropped (keepSeparator adds each match); any other
  // separator splits literally.
  function strSplit(value, separator, keepSeparator) {
    const text = coerceToString(value);
    if (separator === null || separator === undefined) {
      return text.split(/[ \t\n\r]+/).filter((part) => part.length > 0);
    }
    if (typeof separator !== "string") {
      throw new Error("split() separator must be a string or null");
    }
    if (/[(\[*+?\\]/.test(separator)) {
      let regex;
      try {
        regex = new RegExp(separator, "g");
      } catch (error) {
        throw new Error("Invalid regex pattern in split(): " + (error && error.message ? error.message : String(error)));
      }
      const keep = keepSeparator === true;
      const result = [];
      let last = 0;
      for (const match of text.matchAll(regex)) {
        if (match.index > last) result.push(text.slice(last, match.index));
        if (keep) result.push(match[0]);
        last = match.index + match[0].length;
      }
      if (last < text.length) result.push(text.slice(last));
      return result;
    }
    if (separator === "") return [text];
    return text.split(separator);
  }
  function strStartsWith(value, prefix) {
    return coerceToString(value).startsWith(coerceToString(prefix));
  }
  function strEndsWith(value, suffix) {
    return coerceToString(value).endsWith(coerceToString(suffix));
  }
  // .NET PadLeft / PadRight: one pad character (the first of `pad`, default space).
  function padCharOf(pad) {
    return typeof pad === "string" && pad.length > 0 ? pad[0] : " ";
  }
  function strPadStart(value, length, pad) {
    const text = coerceToString(value);
    const width = coerceToInt(length);
    return text.length >= width ? text : padCharOf(pad).repeat(width - text.length) + text;
  }
  function strPadEnd(value, length, pad) {
    const text = coerceToString(value);
    const width = coerceToInt(length);
    return text.length >= width ? text : text + padCharOf(pad).repeat(width - text.length);
  }

  // Interpreter includes(): same value kind and the same printed text. Strings keep the
  // substring test (a JavaScript-only convenience; the interpreter wants an array).
  function valueKind(value) {
    if (value === null || value === undefined) return "null";
    if (Array.isArray(value)) return "array";
    if (isVariant(value)) return "variant";
    return typeof value;
  }
  function sameKindAndText(left, right) {
    return valueKind(left) === valueKind(right) && formatValue(left) === formatValue(right);
  }
  function strIncludes(value, search) {
    if (Array.isArray(value)) {
      return value.some((item) => sameKindAndText(item, search));
    }
    return coerceToString(value).includes(coerceToString(search));
  }
  function strRepeat(value, count) {
    const times = coerceToInt(count);
    if (times < 0) {
      throw new Error("repeat() count must be non-negative");
    }
    return coerceToString(value).repeat(times);
  }
  function compileRegex(pattern, flags) {
    try {
      return new RegExp(coerceToString(pattern), flags || "");
    } catch (error) {
      throw new Error("Invalid regex pattern: " + (error && error.message ? error.message : String(error)));
    }
  }
  function strRegexMatch(value, pattern) {
    return compileRegex(pattern).test(coerceToString(value));
  }

  // .NET substitutions: $n / ${n} / ${name}, $$, $& and $0, $`, $', $+ (last group), $_.
  // $n takes the longest digit run that names an existing group; anything else is literal.
  function expandDotnetReplacement(replacement, match, input) {
    const groupCount = match.length - 1;
    let out = "";
    for (let i = 0; i < replacement.length; i++) {
      const ch = replacement[i];
      if (ch !== "$" || i + 1 >= replacement.length) {
        out += ch;
        continue;
      }
      const next = replacement[i + 1];
      if (next === "$") { out += "$"; i++; continue; }
      if (next === "&") { out += match[0]; i++; continue; }
      if (next === "`") { out += input.slice(0, match.index); i++; continue; }
      if (next === "'") { out += input.slice(match.index + match[0].length); i++; continue; }
      if (next === "_") { out += input; i++; continue; }
      if (next === "+") { out += groupCount > 0 ? (match[groupCount] ?? "") : ""; i++; continue; }
      if (next === "{") {
        const close = replacement.indexOf("}", i + 2);
        if (close > i + 2) {
          const name = replacement.slice(i + 2, close);
          if (/^\d+$/.test(name) && Number(name) <= groupCount) {
            out += match[Number(name)] ?? "";
            i = close;
            continue;
          }
          if (match.groups && Object.prototype.hasOwnProperty.call(match.groups, name)) {
            out += match.groups[name] ?? "";
            i = close;
            continue;
          }
        }
        out += ch;
        continue;
      }
      if (next >= "0" && next <= "9") {
        let end = i + 1;
        while (end < replacement.length && replacement[end] >= "0" && replacement[end] <= "9") end++;
        let digits = replacement.slice(i + 1, end);
        while (digits.length > 0 && Number(digits) > groupCount) digits = digits.slice(0, -1);
        if (digits.length > 0) {
          out += match[Number(digits)] ?? "";
          i += digits.length;
          continue;
        }
      }
      out += ch;
    }
    return out;
  }
  function strRegexReplace(value, pattern, replacement) {
    const input = coerceToString(value);
    const template = coerceToString(replacement);
    const regex = compileRegex(pattern, "g");
    let out = "";
    let last = 0;
    for (const match of input.matchAll(regex)) {
      out += input.slice(last, match.index) + expandDotnetReplacement(template, match, input);
      last = match.index + match[0].length;
    }
    return out + input.slice(last);
  }
  // Every match as { text, groups }: groups[0] is the whole match, unmatched groups are "".
  function strRegexFind(value, pattern) {
    const input = coerceToString(value);
    const result = [];
    for (const match of input.matchAll(compileRegex(pattern, "g"))) {
      const groups = [];
      for (let i = 0; i < match.length; i++) groups.push(match[i] ?? "");
      result.push({ text: match[0], groups });
    }
    return result;
  }

  // Null-safe boundary coercion: null -> "" (unlike string(null) -> "null" in the interpreter).
  function strText(value) {
    requireCallArity("text", Array.prototype.slice.call(arguments), 1, 1);
    return value === null || value === undefined ? "" : coerceToString(value);
  }
  function strTrimText(value) {
    requireCallArity("trimText", Array.prototype.slice.call(arguments), 1, 1);
    return dotnetTrim(strText(value));
  }

  // ---- normalizeText / tokenize / tokenOverlap / similarity / extractNumbers ----

  function textOptionFlag(options, key, fallback) {
    if (options === null || typeof options !== "object" || Array.isArray(options) || isVariant(options)) return fallback;
    const value = options[key];
    return typeof value === "boolean" ? value : fallback;
  }

  function normalizeTextValue(text, options) {
    let normalized = text;
    if (textOptionFlag(options, "lowercase", true)) {
      normalized = mapCaseSimple(normalized, false);
    }
    if (textOptionFlag(options, "stripDiacritics", true)) {
      normalized = normalized.normalize("NFD").replace(/\p{Mn}/gu, "").normalize("NFC");
    }
    if (textOptionFlag(options, "removePunctuation", true)) {
      // Per UTF-16 unit, like .NET char.IsLetterOrDigit / char.IsWhiteSpace.
      let out = "";
      for (let i = 0; i < normalized.length; i++) {
        const unit = normalized[i];
        out += letterOrDigitChar.test(unit) || dotnetSpaceChar.test(unit) ? unit : " ";
      }
      normalized = out;
    }
    if (textOptionFlag(options, "collapseWhitespace", true)) {
      normalized = dotnetTrim(normalized.replace(dotnetSpaceRun, " "));
    }
    return normalized;
  }

  function tokenizeNormalized(text) {
    return text.split(" ").filter((token) => token.length > 0);
  }

  function strNormalizeText(value, options) {
    requireCallArity("normalizeText", Array.prototype.slice.call(arguments), 1, 2);
    return normalizeTextValue(requireStringArg("normalizeText", value, "(string, options?)"), options);
  }

  function strTokenize(value, options) {
    requireCallArity("tokenize", Array.prototype.slice.call(arguments), 1, 2);
    return tokenizeNormalized(normalizeTextValue(requireStringArg("tokenize", value, "(string, options?)"), options));
  }

  function tokenSet(text, options) {
    return new Set(tokenizeNormalized(normalizeTextValue(text, options)));
  }

  function strTokenOverlap(left, right, options) {
    requireCallArity("tokenOverlap", Array.prototype.slice.call(arguments), 2, 3);
    if (typeof left !== "string" || typeof right !== "string") {
      throw new Error("tokenOverlap() expects (string, string, options?)");
    }
    const leftSet = tokenSet(left, options);
    const rightSet = tokenSet(right, options);
    const shared = Array.from(leftSet).filter((token) => rightSet.has(token)).sort();
    const unionCount = new Set([...leftSet, ...rightSet]).size;
    return {
      sharedCount: shared.length,
      leftCount: leftSet.size,
      rightCount: rightSet.size,
      jaccard: unionCount === 0 ? 1 : shared.length / unionCount,
      sharedTokens: shared
    };
  }

  function jaccardSimilarity(left, right, options) {
    const leftSet = tokenSet(left, options);
    const rightSet = tokenSet(right, options);
    if (leftSet.size === 0 && rightSet.size === 0) return 1;
    let intersection = 0;
    leftSet.forEach((token) => { if (rightSet.has(token)) intersection++; });
    const union = new Set([...leftSet, ...rightSet]).size;
    return union === 0 ? 0 : intersection / union;
  }

  function characterNgrams(text, size) {
    const compact = text.split(" ").join("");
    const grams = new Set();
    if (compact.length === 0) return grams;
    if (compact.length <= size) {
      grams.add(compact);
      return grams;
    }
    for (let i = 0; i <= compact.length - size; i++) grams.add(compact.substring(i, i + size));
    return grams;
  }

  function strSimilarity(left, right, method, options) {
    requireCallArity("similarity", Array.prototype.slice.call(arguments), 2, 4);
    if (typeof left !== "string" || typeof right !== "string") {
      throw new Error("similarity() expects (string, string, method?, options?)");
    }
    const kind = typeof method === "string" ? dotnetTrim(method).toLowerCase() : "jaccard";
    switch (kind) {
      case "exact":
        return normalizeTextValue(left, options) === normalizeTextValue(right, options) ? 1 : 0;
      case "contains": {
        const a = normalizeTextValue(left, options);
        const b = normalizeTextValue(right, options);
        if (a.length === 0 && b.length === 0) return 1;
        if (a.includes(b) || b.includes(a)) return 1;
        return jaccardSimilarity(left, right, options);
      }
      case "char-ngram": {
        const a = characterNgrams(normalizeTextValue(left, options), 3);
        const b = characterNgrams(normalizeTextValue(right, options), 3);
        if (a.size === 0 && b.size === 0) return 1;
        let shared = 0;
        a.forEach((gram) => { if (b.has(gram)) shared++; });
        const total = a.size + b.size;
        return total === 0 ? 0 : (2 * shared) / total;
      }
      default:
        return jaccardSimilarity(left, right, options);
    }
  }

  const INT32_MIN = -2147483648;
  const INT32_MAX = 2147483647;

  // Numbers in text: "1.5" and "4,25" are floats, "12" an int; ints outside int32 are skipped.
  function strExtractNumbers(value) {
    requireCallArity("extractNumbers", Array.prototype.slice.call(arguments), 1, 1);
    const text = requireStringArg("extractNumbers", value, "a string");
    const values = [];
    for (const match of text.matchAll(/-?\d+(?:[.,]\d+)?/g)) {
      const literal = match[0].replace(",", ".");
      const parsed = Number(literal);
      if (literal.includes(".")) {
        values.push(parsed);
      } else if (parsed >= INT32_MIN && parsed <= INT32_MAX) {
        values.push(parsed === 0 ? 0 : parsed);
      }
    }
    return values;
  }

  // ---- UTF-8, base64, URL encoding, hashes ----

  // UTF-8 bytes of a string; a lone surrogate becomes U+FFFD like .NET Encoding.UTF8.
  function utf8Bytes(text) {
    const bytes = [];
    for (let i = 0; i < text.length; i++) {
      let code = text.charCodeAt(i);
      if (code >= 0xd800 && code <= 0xdbff && i + 1 < text.length) {
        const low = text.charCodeAt(i + 1);
        if (low >= 0xdc00 && low <= 0xdfff) {
          code = 0x10000 + ((code - 0xd800) << 10) + (low - 0xdc00);
          i++;
        } else {
          code = 0xfffd;
        }
      } else if (code >= 0xd800 && code <= 0xdfff) {
        code = 0xfffd;
      }
      if (code < 0x80) {
        bytes.push(code);
      } else if (code < 0x800) {
        bytes.push(0xc0 | (code >> 6), 0x80 | (code & 0x3f));
      } else if (code < 0x10000) {
        bytes.push(0xe0 | (code >> 12), 0x80 | ((code >> 6) & 0x3f), 0x80 | (code & 0x3f));
      } else {
        bytes.push(0xf0 | (code >> 18), 0x80 | ((code >> 12) & 0x3f), 0x80 | ((code >> 6) & 0x3f), 0x80 | (code & 0x3f));
      }
    }
    return bytes;
  }

  // Length of the valid UTF-8 sequence starting at `at`, or 0 (overlong, surrogate, truncated).
  function utf8SequenceLength(bytes, at) {
    const first = bytes[at];
    if (first < 0x80) return 1;
    let length;
    let min;
    if (first >= 0xc2 && first <= 0xdf) { length = 2; min = 0x80; }
    else if (first >= 0xe0 && first <= 0xef) { length = 3; min = 0x800; }
    else if (first >= 0xf0 && first <= 0xf4) { length = 4; min = 0x10000; }
    else return 0;
    if (at + length > bytes.length) return 0;
    let code = first & (0xff >> (length + 1));
    for (let k = 1; k < length; k++) {
      const next = bytes[at + k];
      if ((next & 0xc0) !== 0x80) return 0;
      code = (code << 6) | (next & 0x3f);
    }
    if (code < min || code > 0x10ffff || (code >= 0xd800 && code <= 0xdfff)) return 0;
    return length;
  }

  function utf8SequenceText(bytes, at, length) {
    let code = length === 1 ? bytes[at] : bytes[at] & (0xff >> (length + 1));
    for (let k = 1; k < length; k++) code = (code << 6) | (bytes[at + k] & 0x3f);
    return String.fromCodePoint(code);
  }

  // Decodes UTF-8 with U+FFFD for invalid input (the WHATWG / .NET replacement rules).
  function utf8Decode(bytes) {
    if (typeof TextDecoder === "function") {
      return new TextDecoder("utf-8").decode(new Uint8Array(bytes));
    }
    let out = "";
    for (let i = 0; i < bytes.length;) {
      const length = utf8SequenceLength(bytes, i);
      if (length === 0) {
        out += "�";
        i++;
      } else {
        out += utf8SequenceText(bytes, i, length);
        i += length;
      }
    }
    return out;
  }

  const BASE64_ALPHABET = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";

  function base64FromBytes(bytes) {
    let out = "";
    for (let i = 0; i < bytes.length; i += 3) {
      const b0 = bytes[i];
      const b1 = i + 1 < bytes.length ? bytes[i + 1] : 0;
      const b2 = i + 2 < bytes.length ? bytes[i + 2] : 0;
      out += BASE64_ALPHABET[b0 >> 2] + BASE64_ALPHABET[((b0 & 3) << 4) | (b1 >> 4)];
      out += i + 1 < bytes.length ? BASE64_ALPHABET[((b1 & 15) << 2) | (b2 >> 6)] : "=";
      out += i + 2 < bytes.length ? BASE64_ALPHABET[b2 & 63] : "=";
    }
    return out;
  }

  // Convert.FromBase64String: whitespace ignored, length a multiple of 4, up to two '='.
  function bytesFromBase64(text) {
    const compact = text.replace(/[ \t\r\n]/g, "");
    if (compact.length % 4 !== 0 || !/^[A-Za-z0-9+/]*={0,2}$/.test(compact)) {
      throw new Error("base64Decode() invalid base64 string");
    }
    const bytes = [];
    let buffer = 0;
    let bits = 0;
    for (let i = 0; i < compact.length && compact[i] !== "="; i++) {
      buffer = ((buffer << 6) | BASE64_ALPHABET.indexOf(compact[i])) & 0xffffff;
      bits += 6;
      if (bits >= 8) {
        bits -= 8;
        bytes.push((buffer >> bits) & 0xff);
      }
    }
    return bytes;
  }

  function base64EncodeBuiltin(value) {
    requireCallArity("base64Encode", Array.prototype.slice.call(arguments), 1, 1);
    return base64FromBytes(utf8Bytes(requireStringArg("base64Encode", value, "a string argument")));
  }

  function base64DecodeBuiltin(value) {
    requireCallArity("base64Decode", Array.prototype.slice.call(arguments), 1, 1);
    return utf8Decode(bytesFromBase64(requireStringArg("base64Decode", value, "a string argument")));
  }

  // Uri.EscapeDataString: only A-Z a-z 0-9 - _ . ~ stay literal.
  function urlEncodeBuiltin(value) {
    requireCallArity("urlEncode", Array.prototype.slice.call(arguments), 1, 1);
    const text = requireStringArg("urlEncode", value, "a string argument");
    let wellFormed = "";
    for (let i = 0; i < text.length; i++) {
      const code = text.charCodeAt(i);
      if (code >= 0xd800 && code <= 0xdbff && i + 1 < text.length) {
        const low = text.charCodeAt(i + 1);
        if (low >= 0xdc00 && low <= 0xdfff) {
          wellFormed += text[i] + text[i + 1];
          i++;
          continue;
        }
      }
      wellFormed += code >= 0xd800 && code <= 0xdfff ? "�" : text[i];
    }
    return encodeURIComponent(wellFormed).replace(/[!'()*]/g,
      (ch) => "%" + ch.charCodeAt(0).toString(16).toUpperCase());
  }

  // Uri.UnescapeDataString: %XX runs that form valid UTF-8 are decoded; anything else
  // (a bad escape, a byte that is not valid UTF-8) stays as written. '+' is not a space.
  function urlDecodeBuiltin(value) {
    requireCallArity("urlDecode", Array.prototype.slice.call(arguments), 1, 1);
    const text = requireStringArg("urlDecode", value, "a string argument");
    return text.replace(/(?:%[0-9A-Fa-f]{2})+/g, (run) => {
      const bytes = [];
      for (let i = 0; i < run.length; i += 3) bytes.push(parseInt(run.substr(i + 1, 2), 16));
      let out = "";
      for (let i = 0; i < bytes.length;) {
        const length = utf8SequenceLength(bytes, i);
        if (length === 0) {
          out += run.substr(i * 3, 3);
          i++;
        } else {
          out += utf8SequenceText(bytes, i, length);
          i += length;
        }
      }
      return out;
    });
  }

  function hexOfWords(words, littleEndian) {
    let out = "";
    for (const word of words) {
      for (let k = 0; k < 4; k++) {
        const shift = littleEndian ? k * 8 : 24 - k * 8;
        out += ((word >>> shift) & 0xff).toString(16).padStart(2, "0");
      }
    }
    return out;
  }

  // Message padding shared by MD5 (little-endian length) and SHA-256 (big-endian length).
  function padHashMessage(bytes, littleEndian) {
    const padded = bytes.slice();
    padded.push(0x80);
    while (padded.length % 64 !== 56) padded.push(0);
    const bitLength = bytes.length * 8;
    for (let k = 0; k < 8; k++) {
      const shift = littleEndian ? k : 7 - k;
      padded.push(Math.floor(bitLength / Math.pow(2, 8 * shift)) & 0xff);
    }
    return padded;
  }

  const MD5_SHIFTS = [7, 12, 17, 22, 5, 9, 14, 20, 4, 11, 16, 23, 6, 10, 15, 21];
  let md5Constants = null;

  function md5Hex(bytes) {
    if (md5Constants === null) {
      md5Constants = [];
      for (let i = 0; i < 64; i++) md5Constants.push(Math.floor(Math.abs(Math.sin(i + 1)) * 4294967296) >>> 0);
    }
    const padded = padHashMessage(bytes, true);
    let a0 = 0x67452301;
    let b0 = 0xefcdab89;
    let c0 = 0x98badcfe;
    let d0 = 0x10325476;
    const m = new Array(16);
    for (let offset = 0; offset < padded.length; offset += 64) {
      for (let i = 0; i < 16; i++) {
        const at = offset + i * 4;
        m[i] = (padded[at] | (padded[at + 1] << 8) | (padded[at + 2] << 16) | (padded[at + 3] << 24)) >>> 0;
      }
      let a = a0;
      let b = b0;
      let c = c0;
      let d = d0;
      for (let i = 0; i < 64; i++) {
        let f;
        let g;
        if (i < 16) { f = (b & c) | (~b & d); g = i; }
        else if (i < 32) { f = (d & b) | (~d & c); g = (5 * i + 1) % 16; }
        else if (i < 48) { f = b ^ c ^ d; g = (3 * i + 5) % 16; }
        else { f = c ^ (b | ~d); g = (7 * i) % 16; }
        f = (f + a + md5Constants[i] + m[g]) >>> 0;
        a = d;
        d = c;
        c = b;
        const shift = MD5_SHIFTS[(i >> 4) * 4 + (i % 4)];
        b = (b + ((f << shift) | (f >>> (32 - shift)))) >>> 0;
      }
      a0 = (a0 + a) >>> 0;
      b0 = (b0 + b) >>> 0;
      c0 = (c0 + c) >>> 0;
      d0 = (d0 + d) >>> 0;
    }
    return hexOfWords([a0, b0, c0, d0], true);
  }

  const SHA256_K = [
    0x428a2f98, 0x71374491, 0xb5c0fbcf, 0xe9b5dba5, 0x3956c25b, 0x59f111f1, 0x923f82a4, 0xab1c5ed5,
    0xd807aa98, 0x12835b01, 0x243185be, 0x550c7dc3, 0x72be5d74, 0x80deb1fe, 0x9bdc06a7, 0xc19bf174,
    0xe49b69c1, 0xefbe4786, 0x0fc19dc6, 0x240ca1cc, 0x2de92c6f, 0x4a7484aa, 0x5cb0a9dc, 0x76f988da,
    0x983e5152, 0xa831c66d, 0xb00327c8, 0xbf597fc7, 0xc6e00bf3, 0xd5a79147, 0x06ca6351, 0x14292967,
    0x27b70a85, 0x2e1b2138, 0x4d2c6dfc, 0x53380d13, 0x650a7354, 0x766a0abb, 0x81c2c92e, 0x92722c85,
    0xa2bfe8a1, 0xa81a664b, 0xc24b8b70, 0xc76c51a3, 0xd192e819, 0xd6990624, 0xf40e3585, 0x106aa070,
    0x19a4c116, 0x1e376c08, 0x2748774c, 0x34b0bcb5, 0x391c0cb3, 0x4ed8aa4a, 0x5b9cca4f, 0x682e6ff3,
    0x748f82ee, 0x78a5636f, 0x84c87814, 0x8cc70208, 0x90befffa, 0xa4506ceb, 0xbef9a3f7, 0xc67178f2
  ];

  function sha256Hex(bytes) {
    const rotr = (x, n) => (x >>> n) | (x << (32 - n));
    const padded = padHashMessage(bytes, false);
    const h = [0x6a09e667, 0xbb67ae85, 0x3c6ef372, 0xa54ff53a, 0x510e527f, 0x9b05688c, 0x1f83d9ab, 0x5be0cd19];
    const w = new Array(64);
    for (let offset = 0; offset < padded.length; offset += 64) {
      for (let i = 0; i < 16; i++) {
        const at = offset + i * 4;
        w[i] = ((padded[at] << 24) | (padded[at + 1] << 16) | (padded[at + 2] << 8) | padded[at + 3]) >>> 0;
      }
      for (let i = 16; i < 64; i++) {
        const s0 = rotr(w[i - 15], 7) ^ rotr(w[i - 15], 18) ^ (w[i - 15] >>> 3);
        const s1 = rotr(w[i - 2], 17) ^ rotr(w[i - 2], 19) ^ (w[i - 2] >>> 10);
        w[i] = (w[i - 16] + s0 + w[i - 7] + s1) >>> 0;
      }
      let [a, b, c, d, e, f, g, hh] = h;
      for (let i = 0; i < 64; i++) {
        const s1 = rotr(e, 6) ^ rotr(e, 11) ^ rotr(e, 25);
        const ch = (e & f) ^ (~e & g);
        const t1 = (hh + s1 + ch + SHA256_K[i] + w[i]) >>> 0;
        const s0 = rotr(a, 2) ^ rotr(a, 13) ^ rotr(a, 22);
        const maj = (a & b) ^ (a & c) ^ (b & c);
        const t2 = (s0 + maj) >>> 0;
        hh = g;
        g = f;
        f = e;
        e = (d + t1) >>> 0;
        d = c;
        c = b;
        b = a;
        a = (t1 + t2) >>> 0;
      }
      h[0] = (h[0] + a) >>> 0;
      h[1] = (h[1] + b) >>> 0;
      h[2] = (h[2] + c) >>> 0;
      h[3] = (h[3] + d) >>> 0;
      h[4] = (h[4] + e) >>> 0;
      h[5] = (h[5] + f) >>> 0;
      h[6] = (h[6] + g) >>> 0;
      h[7] = (h[7] + hh) >>> 0;
    }
    return hexOfWords(h, false);
  }

  function md5Builtin(value) {
    requireCallArity("md5", Array.prototype.slice.call(arguments), 1, 1);
    return md5Hex(utf8Bytes(requireStringArg("md5", value, "a string argument")));
  }

  function sha256Builtin(value) {
    requireCallArity("sha256", Array.prototype.slice.call(arguments), 1, 1);
    return sha256Hex(utf8Bytes(requireStringArg("sha256", value, "a string argument")));
  }

  const strStdLib = {
    length: lengthBuiltin,
    upper: strUpper,
    lower: lowerBuiltin,
    trim: strTrim,
    substring: substringBuiltin,
    indexOf: indexOfBuiltin,
    replace: replaceBuiltin,
    split: strSplit,
    join: joinBuiltin,
    startsWith: strStartsWith,
    endsWith: strEndsWith,
    padStart: strPadStart,
    padEnd: strPadEnd,
    includes: strIncludes,
    repeat: strRepeat,
    regexMatch: strRegexMatch,
    regexReplace: strRegexReplace,
    regexFind: strRegexFind,
    text: strText,
    trimText: strTrimText,
    normalizeText: strNormalizeText,
    tokenize: strTokenize,
    tokenOverlap: strTokenOverlap,
    similarity: strSimilarity,
    extractNumbers: strExtractNumbers,
    base64Encode: base64EncodeBuiltin,
    base64Decode: base64DecodeBuiltin,
    md5: md5Builtin,
    sha256: sha256Builtin
  };

  // Inside a @worker() actor, printed lines go to the page (or parent worker) in order with the
  // worker's replies instead of to the worker's own console.
  let printSink = null;

  function printText(text) {
    if (printSink) {
      printSink(text);
    } else if (typeof console !== "undefined") {
      console.log(text);
    }
  }

  function ioPrint(value) {
    printText(formatValue(value));
    return null;
  }

  function ioInput(promptText) {
    if (typeof process !== "undefined" && process.env && typeof process.env.MALDA_INPUT === "string") {
      return process.env.MALDA_INPUT;
    }
    if (typeof window !== "undefined" && typeof window.prompt === "function") {
      const result = window.prompt(promptText === undefined || promptText === null ? "" : coerceToString(promptText));
      return result === null ? "" : result;
    }
    return "";
  }

  // ---- io.store*: a persistent key-value store ----
  // The store lives in IndexedDB (database "malda", object store "store"; localStorage under
  // "malda.store." when IndexedDB is missing, memory as a last resort). Reads must not wait, so
  // the whole store is loaded into a mirror before main() runs (the compiler emits
  // `await mlRuntime.io.storeReady()`) and every change is written through in order. Values are
  // the JSON the interpreter and C# write under ./.malda/store/ (IoStore.cs): dicts, object
  // literals, variants and buffers are tagged so they read back as what was stored.
  const STORE_MAX_KEY = 256;
  const storeState = { backend: null, loaded: false, loading: null, data: new Map(), db: null, writes: Promise.resolve() };

  function storeKey(name, key) {
    if (typeof key !== "string" || key.length === 0 || key.length > STORE_MAX_KEY) {
      throw new Error("io." + name + "() key must be a non-empty string of at most " + STORE_MAX_KEY + " characters.");
    }
    return key;
  }

  function cannotStore(what) {
    return new Error(what + " cannot be stored: io.storeSet() takes null, bools, numbers, strings, arrays, dicts, variants and buffers.");
  }

  function toStoreJson(value, open) {
    if (value === null || value === undefined) return null;
    const type = typeof value;
    if (type === "string" || type === "boolean") return value;
    if (type === "number") {
      if (Number.isFinite(value)) return value;
      return { $t: "number", v: Number.isNaN(value) ? "NaN" : (value > 0 ? "Infinity" : "-Infinity") };
    }
    if (type === "function") throw cannotStore("A function");
    if (type !== "object") throw cannotStore("A class instance or host object");
    if (actorsRuntime.isActorRef(value)) throw cannotStore("An actor reference");
    if (open.has(value)) throw new Error("io.storeSet() cannot store a value that contains itself.");
    open.add(value);
    try {
      if (isBuffer(value)) {
        return { $t: "buffer", kind: bufKindName(value), b64: base64FromBytes(new Uint8Array(value.buffer, value.byteOffset, value.byteLength)) };
      }
      if (Array.isArray(value)) return value.map((item) => toStoreJson(item, open));
      if (isVariant(value)) return { $t: "variant", tag: value.tag, v: value.payload.map((item) => toStoreJson(item, open)) };
      const proto = Object.getPrototypeOf(value);
      if (proto !== Object.prototype && proto !== null) throw cannotStore("A class instance or host object");
      const entries = {};
      Object.keys(value).forEach((key) => { entries[key] = toStoreJson(value[key], open); });
      return { $t: isMaldaDict(value) ? "dict" : "object", v: entries };
    } finally {
      open.delete(value);
    }
  }

  function fromStoreJson(json) {
    if (json === null || typeof json !== "object") return json;
    if (Array.isArray(json)) return json.map(fromStoreJson);
    switch (json.$t) {
      case "dict": {
        const dict = markDict({});
        Object.keys(json.v).forEach((key) => { dict[key] = fromStoreJson(json.v[key]); });
        return dict;
      }
      case "object": {
        const literal = {};
        Object.keys(json.v).forEach((key) => { literal[key] = fromStoreJson(json.v[key]); });
        return literal;
      }
      case "variant":
        return variant(json.tag, json.v.map(fromStoreJson));
      case "number":
        return json.v === "NaN" ? NaN : (json.v === "Infinity" ? Infinity : -Infinity);
      case "buffer": {
        const bytes = Uint8Array.from(bytesFromBase64(json.b64));
        if (json.kind === "uint8") return bytes;
        const Kind = json.kind === "float64" ? Float64Array : (json.kind === "float32" ? Float32Array : Int32Array);
        return new Kind(bytes.buffer, 0, bytes.byteLength / Kind.BYTES_PER_ELEMENT);
      }
      default:
        throw new Error("io.storeGet() found a stored value it cannot read.");
    }
  }

  function storeLocalStorage() {
    try {
      return typeof localStorage !== "undefined" && localStorage ? localStorage : null;
    } catch (_error) {
      return null; // access denied (sandboxed frame, privacy mode)
    }
  }

  function loadSyncBackend() {
    const local = storeLocalStorage();
    storeState.backend = local ? "localStorage" : "memory";
    if (local) {
      for (let i = 0; i < local.length; i++) {
        const name = local.key(i);
        if (name && name.indexOf("malda.store.") === 0) storeState.data.set(name.slice(12), local.getItem(name));
      }
    }
    storeState.loaded = true;
  }

  function idbRequest(request) {
    return new Promise((resolve, reject) => {
      request.onsuccess = () => resolve(request.result);
      request.onerror = () => reject(request.error || new Error("IndexedDB request failed"));
    });
  }

  // Loads the store before main(); safe to call more than once.
  function storeReady() {
    if (storeState.loaded) return Promise.resolve(null);
    if (storeState.loading) return storeState.loading;
    const idb = typeof indexedDB !== "undefined" ? indexedDB : null;
    if (!idb) {
      loadSyncBackend();
      return Promise.resolve(null);
    }
    storeState.loading = (async () => {
      try {
        const open = idb.open("malda", 1);
        open.onupgradeneeded = () => {
          if (!open.result.objectStoreNames.contains("store")) open.result.createObjectStore("store");
        };
        const db = await idbRequest(open);
        const tx = db.transaction("store", "readonly");
        const store = tx.objectStore("store");
        const [keys, values] = await Promise.all([idbRequest(store.getAllKeys()), idbRequest(store.getAll())]);
        keys.forEach((key, i) => storeState.data.set(String(key), values[i]));
        storeState.db = db;
        storeState.backend = "indexedDB";
        storeState.loaded = true;
      } catch (_error) {
        // IndexedDB blocked (some file:// and private modes): fall back to localStorage.
        storeState.data.clear();
        loadSyncBackend();
      }
      return null;
    })();
    return storeState.loading;
  }

  function storeLoaded(name) {
    if (storeState.loaded) return;
    if (typeof indexedDB === "undefined") {
      loadSyncBackend();
      return;
    }
    throw new Error("io." + name + "() ran before the store finished loading. Call it from main() or later (the compiled program waits for io.storeReady()), not from a worker.");
  }

  function persist(key, text) {
    if (storeState.backend === "localStorage") {
      const local = storeLocalStorage();
      if (text === null) local.removeItem("malda.store." + key);
      else local.setItem("malda.store." + key, text);
      return;
    }
    if (storeState.backend !== "indexedDB") return;
    const db = storeState.db;
    storeState.writes = storeState.writes.then(() => new Promise((resolve) => {
      const tx = db.transaction("store", "readwrite");
      const store = tx.objectStore("store");
      if (text === null) store.delete(key);
      else store.put(text, key);
      tx.oncomplete = () => resolve();
      tx.onerror = tx.onabort = () => {
        if (typeof console !== "undefined") console.error("io.storeSet(\"" + key + "\") was not saved: " + (tx.error && tx.error.message));
        resolve();
      };
    }));
  }

  function storeGet(key, fallback) {
    const name = storeKey("storeGet", key);
    storeLoaded("storeGet");
    if (!storeState.data.has(name)) return fallback === undefined ? null : fallback;
    return fromStoreJson(JSON.parse(storeState.data.get(name)).value);
  }

  function storeSet(key, value) {
    const name = storeKey("storeSet", key);
    const text = JSON.stringify({ key: name, value: toStoreJson(value, new Set()) });
    storeLoaded("storeSet");
    storeState.data.set(name, text);
    persist(name, text);
    return null;
  }

  function storeRemove(key) {
    const name = storeKey("storeRemove", key);
    storeLoaded("storeRemove");
    if (!storeState.data.has(name)) return false;
    storeState.data.delete(name);
    persist(name, null);
    return true;
  }

  function storeKeys() {
    storeLoaded("storeKeys");
    return Array.from(storeState.data.keys()).sort((a, b) => (a < b ? -1 : a > b ? 1 : 0));
  }

  // Resolves when every write so far has reached IndexedDB (tests, and before leaving a page).
  function storeFlush() {
    return storeState.writes.then(() => null);
  }

  // ---- Browser files: open, save, download, drop ----
  function fileOptions(options) {
    return options && typeof options === "object" && !Array.isArray(options) ? options : {};
  }

  function readAs(options) {
    const as = options.as === undefined || options.as === null ? "text" : coerceToString(options.as);
    if (as !== "text" && as !== "bytes") throw new Error("io file option \"as\" must be \"text\" or \"bytes\".");
    return as;
  }

  async function fileRecord(file, as, handle) {
    const record = { name: file.name, size: file.size, type: file.type || "", lastModified: file.lastModified || 0, handle: handle || null };
    if (as === "bytes") record.bytes = new Uint8Array(await file.arrayBuffer());
    else record.text = await file.text();
    return markDict(record);
  }

  function acceptList(accept) {
    if (accept === undefined || accept === null) return [];
    const items = Array.isArray(accept) ? accept : coerceToString(accept).split(",");
    return items.map((item) => coerceToString(item).trim()).filter((item) => item.length > 0);
  }

  function pickerTypes(accept) {
    const items = acceptList(accept);
    if (items.length === 0) return undefined;
    const map = {};
    items.forEach((item) => {
      if (item.charAt(0) === ".") (map["application/octet-stream"] = map["application/octet-stream"] || []).push(item);
      else map[item] = map[item] || [];
    });
    return [{ description: "Files", accept: map }];
  }

  // The input element route (every browser): must start inside a click / key handler.
  function pickWithInput(accept, multiple) {
    return new Promise((resolve) => {
      const input = document.createElement("input");
      input.type = "file";
      input.multiple = multiple;
      const list = acceptList(accept);
      if (list.length > 0) input.accept = list.join(",");
      input.style.display = "none";
      let settled = false;
      const finish = (files) => {
        if (settled) return;
        settled = true;
        if (input.parentNode) input.parentNode.removeChild(input);
        resolve(files);
      };
      input.addEventListener("change", () => finish(input.files && input.files.length > 0 ? Array.from(input.files) : null));
      input.addEventListener("cancel", () => finish(null));
      (document.body || document.documentElement).appendChild(input);
      input.click();
    });
  }

  // { name, size, type, lastModified, text | bytes, handle } or null when the picker is cancelled;
  // an array with "multiple": true. options: accept (".txt,.md" or ["image/*"]), as ("text" / "bytes").
  async function openFile(options) {
    requireBrowserApi("io.openFile");
    const opts = fileOptions(options);
    const as = readAs(opts);
    const multiple = opts.multiple === true;
    let records;
    if (typeof window.showOpenFilePicker === "function" && opts.picker !== "input") {
      let handles;
      try {
        handles = await window.showOpenFilePicker({ multiple, types: pickerTypes(opts.accept) });
      } catch (error) {
        if (error && error.name === "AbortError") return multiple ? [] : null;
        throw error;
      }
      records = await Promise.all(handles.map(async (handle) => fileRecord(await handle.getFile(), as, handle)));
    } else {
      const files = await pickWithInput(opts.accept, multiple);
      if (!files) return multiple ? [] : null;
      records = await Promise.all(files.map((file) => fileRecord(file, as, null)));
    }
    return multiple ? records : records[0];
  }

  function toBlob(data, type, apiName) {
    if (typeof data === "string") return new Blob([data], { type: type || "text/plain;charset=utf-8" });
    if (ArrayBuffer.isView(data)) return new Blob([data], { type: type || "application/octet-stream" });
    throw new Error("io." + apiName + "() data must be a string or a buffer (buf.bytes, ...).");
  }

  // Saves through a link download (any browser); returns null.
  function downloadFile(name, data, type) {
    requireBrowserApi("io.downloadFile");
    const blob = toBlob(data, type === undefined || type === null ? "" : coerceToString(type), "downloadFile");
    const url = URL.createObjectURL(blob);
    const link = document.createElement("a");
    link.href = url;
    link.download = coerceToString(name) || "download";
    link.style.display = "none";
    (document.body || document.documentElement).appendChild(link);
    link.click();
    link.parentNode.removeChild(link);
    setTimeout(() => URL.revokeObjectURL(url), 1000);
    return null;
  }

  // Writes back to a file from io.openFile when the browser gave a handle (File System Access),
  // else asks where with the save dialog where there is one, else downloads.
  // Returns { name, handle, method: "overwrite" | "saveAs" | "download" }, or null when cancelled.
  async function saveFile(fileOrName, data, options) {
    requireBrowserApi("io.saveFile");
    const opts = fileOptions(options);
    const type = opts.type === undefined || opts.type === null ? "" : coerceToString(opts.type);
    const blob = toBlob(data, type, "saveFile");
    const handle = fileOrName && typeof fileOrName === "object" ? fileOrName.handle : null;
    const name = fileOrName && typeof fileOrName === "object" ? coerceToString(fileOrName.name) : coerceToString(fileOrName);
    const write = async (target) => {
      const writable = await target.createWritable();
      await writable.write(blob);
      await writable.close();
    };
    if (handle && typeof handle.createWritable === "function" && opts.saveAs !== true) {
      await write(handle);
      return markDict({ name: handle.name || name, handle, method: "overwrite" });
    }
    if (typeof window.showSaveFilePicker === "function" && opts.download !== true) {
      let target;
      try {
        target = await window.showSaveFilePicker({ suggestedName: name || undefined, types: pickerTypes(opts.accept) });
      } catch (error) {
        if (error && error.name === "AbortError") return null;
        throw error;
      }
      await write(target);
      return markDict({ name: target.name, handle: target, method: "saveAs" });
    }
    downloadFile(name, data, type);
    return markDict({ name: name || "download", handle: null, method: "download" });
  }

  // Calls callback(files) with the files dropped on target (a selector or an element), read like
  // io.openFile. options: as, hoverClass (a class set while files are dragged over).
  function onFileDrop(target, callback, options) {
    requireBrowserApi("io.onFileDrop");
    const element = typeof target === "string" ? document.querySelector(target) : target;
    if (!element || typeof element.addEventListener !== "function") {
      throw new Error("io.onFileDrop() could not find the drop target " + coerceToString(target) + ".");
    }
    if (typeof callback !== "function") throw new Error("io.onFileDrop() needs a function to call with the dropped files.");
    const opts = fileOptions(options);
    const as = readAs(opts);
    const hoverClass = opts.hoverClass ? coerceToString(opts.hoverClass) : "";
    const hover = (on) => {
      if (hoverClass && element.classList) element.classList[on ? "add" : "remove"](hoverClass);
    };
    element.addEventListener("dragover", (event) => {
      event.preventDefault();
      if (event.dataTransfer) event.dataTransfer.dropEffect = "copy";
      hover(true);
    });
    element.addEventListener("dragleave", () => hover(false));
    element.addEventListener("drop", (event) => {
      event.preventDefault();
      hover(false);
      const files = event.dataTransfer && event.dataTransfer.files ? Array.from(event.dataTransfer.files) : [];
      if (files.length === 0) return;
      Promise.all(files.map((file) => fileRecord(file, as, null)))
        .then((records) => callback(records))
        .catch((error) => { if (typeof console !== "undefined") console.error(error); });
    });
    return null;
  }

  const ioStdLib = {
    print: ioPrint,
    input: ioInput,
    getEnv: getEnvBuiltin,
    getEnvOr: getEnvOrBuiltin,
    hasEnv: hasEnvBuiltin,
    storeGet,
    storeSet,
    storeRemove,
    storeKeys,
    storeReady,
    storeFlush,
    openFile,
    saveFile,
    downloadFile,
    onFileDrop
  };

  // ---- Conversion, type tests, arrays, assertions (interpreter semantics) ----

  // Int32 parse of int.TryParse(NumberStyles.Integer) then double.TryParse(Float), as in
  // BuiltInFunctions.TryCoerceRuntimeValueToInt. Returns null when the value does not convert.
  function tryCoerceToInt32(value) {
    if (typeof value === "number") {
      if (!Number.isFinite(value)) return null;
      return clampToInt32(Math.trunc(value));
    }
    if (typeof value === "boolean") return value ? 1 : 0;
    if (typeof value !== "string") return null;
    const text = dotnetTrim(value);
    if (text.length === 0) return null;
    if (/^[+-]?\d+$/.test(text)) {
      const parsed = Number(text);
      if (parsed >= INT32_MIN && parsed <= INT32_MAX) return parsed === 0 ? 0 : parsed;
    }
    if (/^[+-]?(\d+\.?\d*|\.\d+)([eE][+-]?\d+)?$/.test(text)) {
      const parsed = Number(text);
      return Number.isFinite(parsed) ? clampToInt32(Math.trunc(parsed)) : null;
    }
    return null;
  }

  function clampToInt32(value) {
    if (value <= INT32_MIN) return INT32_MIN;
    if (value >= INT32_MAX) return INT32_MAX;
    return value === 0 ? 0 : value;
  }

  function isNullOrBlank(value) {
    return value === null || value === undefined || (typeof value === "string" && dotnetTrim(value).length === 0);
  }

  function toIntOrBuiltin(value, fallback) {
    requireCallArity("toIntOr", Array.prototype.slice.call(arguments), 2, 2, "value, fallback");
    const fallbackInt = tryCoerceToInt32(fallback);
    if (fallbackInt === null) {
      throw new Error("toIntOr() fallback must be an integer-compatible value");
    }
    if (isNullOrBlank(value)) return fallbackInt;
    const parsed = tryCoerceToInt32(value);
    return parsed === null ? fallbackInt : parsed;
  }

  function toIntOrNullBuiltin(value) {
    requireCallArity("toIntOrNull", Array.prototype.slice.call(arguments), 1, 1);
    if (isNullOrBlank(value)) return null;
    return tryCoerceToInt32(value);
  }

  const BIG_TEN = typeof BigInt === "function" ? BigInt(10) : null;

  // .NET value.ToString("F<places>"): the exact binary value rounded half to even, so
  // 0.125 -> "0.12", 2.5 -> "2" and 1.005 -> "1.00" (its double is just below 1.005).
  function formatFixed(value, places) {
    if (Number.isNaN(value)) return "NaN";
    if (!Number.isFinite(value)) return value > 0 ? "Infinity" : "-Infinity";
    const magnitude = Math.abs(value);
    let digits;
    if (BIG_TEN === null) {
      digits = magnitude.toFixed(Math.min(places, 100)).replace(".", "");
    } else {
      const view = new DataView(new ArrayBuffer(8));
      view.setFloat64(0, magnitude);
      const high = view.getUint32(0);
      const low = view.getUint32(4);
      const biased = (high >>> 20) & 0x7ff;
      let mantissa = (BigInt(high & 0xfffff) << BigInt(32)) | BigInt(low);
      let exponent = -1074;
      if (biased !== 0) {
        mantissa |= BigInt(1) << BigInt(52);
        exponent = biased - 1075;
      }
      let numerator = mantissa;
      for (let i = 0; i < places; i++) numerator *= BIG_TEN;
      let denominator = BigInt(1);
      if (exponent >= 0) numerator <<= BigInt(exponent);
      else denominator <<= BigInt(-exponent);
      let quotient = numerator / denominator;
      const twiceRemainder = (numerator % denominator) * BigInt(2);
      if (twiceRemainder > denominator || (twiceRemainder === denominator && (quotient & BigInt(1)) === BigInt(1))) {
        quotient += BigInt(1);
      }
      digits = quotient.toString();
    }
    if (places > 0) {
      digits = digits.padStart(places + 1, "0");
      digits = digits.slice(0, digits.length - places) + "." + digits.slice(digits.length - places);
    }
    return (value < 0 ? "-" : "") + digits;
  }

  function formatNumberBuiltin(number, decimalPlaces) {
    requireCallArity("formatNumber", Array.prototype.slice.call(arguments), 2, 2, "number, decimalPlaces");
    if (typeof decimalPlaces !== "number" || !Number.isInteger(decimalPlaces)) {
      throw new Error("formatNumber() second argument (decimalPlaces) must be an integer");
    }
    if (decimalPlaces < 0) {
      throw new Error("formatNumber() decimalPlaces must be non-negative");
    }
    if (typeof number !== "number") {
      throw new Error("formatNumber() first argument must be a number");
    }
    return formatFixed(number, decimalPlaces);
  }

  function isStringBuiltin(value) {
    requireCallArity("isString", Array.prototype.slice.call(arguments), 1, 1);
    return typeof value === "string";
  }

  function isArrayBuiltin(value) {
    requireCallArity("isArray", Array.prototype.slice.call(arguments), 1, 1);
    return Array.isArray(value);
  }

  // Dicts, parsed JSON and class instances; not variants, arrays, functions or tasks.
  function isObjectBuiltin(value) {
    requireCallArity("isObject", Array.prototype.slice.call(arguments), 1, 1);
    return isObject(value) && typeof value.then !== "function";
  }

  function reverseBuiltin(value) {
    requireCallArity("reverse", Array.prototype.slice.call(arguments), 1, 1);
    if (!Array.isArray(value)) {
      throw new Error("reverse() expects an array");
    }
    return value.slice().reverse();
  }

  function assertionMessage(message, fallback) {
    return typeof message === "string" ? message : fallback;
  }

  function assertBuiltin(condition, message) {
    const args = Array.prototype.slice.call(arguments);
    if (args.length < 1 || args.length > 2) {
      throw new Error("assert() expects 1-2 arguments: (condition, message?)");
    }
    if (!isTruthy(condition)) {
      throw new Error(assertionMessage(message, "Assertion failed"));
    }
    return null;
  }

  function expectBuiltin(condition, message) {
    requireCallArity("expect", Array.prototype.slice.call(arguments), 1, 2);
    if (!isTruthy(condition)) {
      throw new Error(assertionMessage(message, "Expectation failed"));
    }
    return null;
  }

  function areAssertValuesEqual(a, b) {
    if (a === b) return true;
    if (a == null || b == null) return a == null && b == null;
    if (typeof a === "number" && typeof b === "number") return a === b;
    if (Array.isArray(a) || Array.isArray(b)) {
      if (!Array.isArray(a) || !Array.isArray(b) || a.length !== b.length) return false;
      for (let i = 0; i < a.length; i++) {
        if (!areAssertValuesEqual(a[i], b[i])) return false;
      }
      return true;
    }
    if (isVariant(a) || isVariant(b)) {
      if (!isVariant(a) || !isVariant(b) || a.__maldaTag !== b.__maldaTag) return false;
      const pa = a.__maldaPayload || [];
      const pb = b.__maldaPayload || [];
      if (pa.length !== pb.length) return false;
      for (let i = 0; i < pa.length; i++) {
        if (!areAssertValuesEqual(pa[i], pb[i])) return false;
      }
      return true;
    }
    if (typeof a === "object" && typeof b === "object") {
      const ka = Object.keys(a).filter((k) => k !== "__maldaDict");
      const kb = Object.keys(b).filter((k) => k !== "__maldaDict");
      if (ka.length !== kb.length) return false;
      for (let i = 0; i < ka.length; i++) {
        const key = ka[i];
        if (!Object.prototype.hasOwnProperty.call(b, key)) return false;
        if (!areAssertValuesEqual(a[key], b[key])) return false;
      }
      return true;
    }
    return false;
  }

  function formatAssertValue(value) {
    if (value === null || value === undefined) return "null";
    if (typeof value === "string") return `"${value}"`;
    if (typeof value === "boolean" || typeof value === "number") return String(value);
    try {
      return toJSON(value);
    } catch {
      return String(value);
    }
  }

  function assertEqBuiltin(actual, expected, message) {
    requireCallArity("assertEq", Array.prototype.slice.call(arguments), 2, 3);
    if (!areAssertValuesEqual(actual, expected)) {
      const prefix = typeof message === "string" && message.length > 0 ? `${message}: ` : "assertEq failed: ";
      throw new Error(`${prefix}expected ${formatAssertValue(expected)}, got ${formatAssertValue(actual)}`);
    }
    return null;
  }

  function assertNeqBuiltin(actual, unexpected, message) {
    requireCallArity("assertNeq", Array.prototype.slice.call(arguments), 2, 3);
    if (areAssertValuesEqual(actual, unexpected)) {
      const prefix = typeof message === "string" && message.length > 0 ? `${message}: ` : "assertNeq failed: ";
      throw new Error(`${prefix}expected value different from ${formatAssertValue(unexpected)}`);
    }
    return null;
  }

  function assertThrowsBuiltin(fn, expectedSubstring, message) {
    const args = Array.prototype.slice.call(arguments);
    requireCallArity("assertThrows", args, 1, 3);
    if (typeof fn !== "function") {
      throw new Error("assertThrows() expects a function as its first argument");
    }
    if (args.length >= 2 && expectedSubstring != null && typeof expectedSubstring !== "string") {
      throw new Error("assertThrows() expectedSubstring must be a string or null");
    }
    const prefix = typeof message === "string" && message.length > 0 ? `${message}: ` : "assertThrows failed: ";
    let threw = false;
    let caughtMessage = "";
    try {
      fn();
    } catch (err) {
      threw = true;
      const unwrapped = unwrapMaldaException(err);
      caughtMessage = typeof unwrapped === "string"
        ? unwrapped
        : (unwrapped && typeof unwrapped.message === "string" ? unwrapped.message : String(unwrapped ?? ""));
    }
    if (!threw) {
      throw new Error(`${prefix}expected function to throw, but it completed without error`);
    }
    if (typeof expectedSubstring === "string" && expectedSubstring.length > 0 && caughtMessage.indexOf(expectedSubstring) < 0) {
      throw new Error(`${prefix}expected error containing "${expectedSubstring}", got "${caughtMessage}"`);
    }
    return caughtMessage;
  }

  // A dict or parsed JSON object (not a class instance or variant): what toCsv reads by key.
  function isPlainDict(value) {
    if (value === null || typeof value !== "object" || Array.isArray(value) || isVariant(value)) return false;
    const proto = Object.getPrototypeOf(value);
    return proto === null || proto === Object.prototype;
  }

  function dictKeys(value) {
    return Object.keys(value).filter((key) => key !== "__maldaDict");
  }

  function csvStringOption(options, key, fallback) {
    const value = options[key];
    if (value === null || value === undefined) return fallback;
    const text = typeof value === "string" ? value : formatValue(value);
    return text.length === 0 ? fallback : text;
  }

  function csvBooleanOption(options, key, fallback) {
    const value = options[key];
    if (value === null || value === undefined) return fallback;
    if (typeof value === "boolean") return value;
    if (typeof value === "number" && Number.isInteger(value)) return value !== 0;
    if (typeof value === "string") {
      const text = dotnetTrim(value).toLowerCase();
      if (text === "true") return true;
      if (text === "false") return false;
      if (/^[+-]?\d+$/.test(text)) return Number(text) !== 0;
    }
    return fallback;
  }

  function escapeCsvCell(text, delimiter, quoteAll) {
    const escaped = text.split("\"").join("\"\"");
    const mustQuote = quoteAll || escaped.includes(delimiter) || escaped.includes("\"") ||
      escaped.includes("\n") || escaped.includes("\r");
    return mustQuote ? "\"" + escaped + "\"" : escaped;
  }

  function toCsvBuiltin(rows, second, third) {
    const args = Array.prototype.slice.call(arguments);
    if (args.length < 1 || args.length > 3) {
      throw new Error("toCsv() expects 1-3 arguments: (rows, columns?, options?)");
    }
    if (!Array.isArray(rows)) {
      throw new Error("toCsv() first argument must be an array");
    }
    let columns = [];
    let options = null;
    if (args.length >= 2 && second !== null && second !== undefined) {
      if (Array.isArray(second)) {
        columns = second.map((column) => (typeof column === "string" ? column : formatValue(column)));
      } else if (isObject(second)) {
        options = isPlainDict(second) ? second : null;
      } else {
        throw new Error("toCsv() second argument must be columns array, options object, or null");
      }
    }
    if (args.length === 3) {
      if (isObject(third)) {
        options = isPlainDict(third) ? third : null;
      } else if (third !== null && third !== undefined) {
        throw new Error("toCsv() third argument must be options object or null");
      }
    }
    const delimiter = options ? csvStringOption(options, "delimiter", ",") : ",";
    const newline = options ? csvStringOption(options, "newline", "\n") : "\n";
    const includeHeader = options === null || csvBooleanOption(options, "includeHeader", true);
    const quoteAll = options !== null && csvBooleanOption(options, "quoteAll", false);
    if (columns.length === 0 && rows.length > 0) {
      columns = isPlainDict(rows[0]) ? dictKeys(rows[0]) : ["value"];
    }
    const lines = [];
    if (includeHeader && columns.length > 0) {
      lines.push(columns.map((column) => escapeCsvCell(column, delimiter, quoteAll)).join(delimiter));
    }
    for (const row of rows) {
      const cells = columns.map((column) => {
        let cell = null;
        if (isPlainDict(row)) {
          cell = Object.prototype.hasOwnProperty.call(row, column) && column !== "__maldaDict" ? row[column] : null;
        } else if (column === "value") {
          cell = row;
        }
        const text = cell === null || cell === undefined ? "" : (typeof cell === "string" ? cell : toJSON(cell));
        return escapeCsvCell(text, delimiter, quoteAll);
      });
      lines.push(cells.join(delimiter));
    }
    return lines.join(newline);
  }

  // Parsed objects stay plain JSON objects (typeOf "object"), as in the interpreter.
  function reviveJson(value) {
    return value;
  }

  function parseJSON(text) {
    if (typeof text !== "string") {
      throw new Error("parseJSON() expects a string argument");
    }
    try {
      return reviveJson(JSON.parse(text));
    } catch (error) {
      throw new Error("Invalid JSON string");
    }
  }

  // System.Text.Json's default encoder: printable ASCII stays, except " & ' + < > ` and
  // \ ; \b \f \n \r \t keep short escapes; everything else is \uXXXX (upper-case hex).
  function jsonQuote(text) {
    let out = "\"";
    for (let i = 0; i < text.length; i++) {
      const code = text.charCodeAt(i);
      switch (code) {
        case 0x5c: out += "\\\\"; continue;
        case 0x08: out += "\\b"; continue;
        case 0x0c: out += "\\f"; continue;
        case 0x0a: out += "\\n"; continue;
        case 0x0d: out += "\\r"; continue;
        case 0x09: out += "\\t"; continue;
      }
      if (code < 0x20 || code > 0x7e || code === 0x22 || code === 0x26 || code === 0x27 ||
          code === 0x2b || code === 0x3c || code === 0x3e || code === 0x60) {
        out += "\\u" + code.toString(16).toUpperCase().padStart(4, "0");
      } else {
        out += text[i];
      }
    }
    return out + "\"";
  }

  // toJSON like the interpreter: numbers as printed (1E+20), NaN/Infinity as null, dict and
  // instance fields in order, functions "<Function>", tasks "<Task>". Variants stay
  // { "tag", "payload" } (the interpreter writes "<Variant>"; see the capability matrix).
  function toJSON(value) {
    return toJsonText(value, []);
  }

  function toJsonText(value, seen) {
    if (value === null || value === undefined) return "null";
    switch (typeof value) {
      case "string": return jsonQuote(value);
      case "boolean": return value ? "true" : "false";
      case "number": return Number.isFinite(value) ? formatNumber(value) : "null";
      case "function": return "\"<Function>\"";
      case "bigint": return value.toString();
    }
    if (typeof value.then === "function") return "\"<Task>\"";
    if (seen.indexOf(value) >= 0) {
      throw new Error("toJSON() cannot serialize a cyclic value");
    }
    seen.push(value);
    try {
      if (Array.isArray(value)) {
        return "[" + value.map((item) => toJsonText(item, seen)).join(",") + "]";
      }
      if (isBuffer(value)) {
        return "[" + Array.from(value, (item) => toJsonText(item, seen)).join(",") + "]";
      }
      if (isVariant(value)) {
        return "{\"tag\":" + jsonQuote(coerceToString(value.tag)) + ",\"payload\":" + toJsonText(variantPayload(value), seen) + "}";
      }
      if (typeof value.toJSON === "function" && !isPlainDict(value)) {
        return toJsonText(value.toJSON(), seen);
      }
      const parts = [];
      for (const key of Object.keys(value)) {
        if (key === "__maldaDict") continue;
        parts.push(jsonQuote(key) + ":" + toJsonText(value[key], seen));
      }
      return "{" + parts.join(",") + "}";
    } finally {
      seen.pop();
    }
  }

  const schemaRegistry = Object.create(null);
  const sumTypeRegistry = Object.create(null);

  function normalizePrimitive(typeName) {
    const trimmed = coerceToString(typeName).trim().toLowerCase();
    if (trimmed === "string") return "string";
    if (trimmed === "int" || trimmed === "integer") return "integer";
    if (trimmed === "float" || trimmed === "double" || trimmed === "number") return "number";
    if (trimmed === "bool" || trimmed === "boolean") return "boolean";
    if (trimmed === "array" || trimmed === "list") return "array";
    if (trimmed === "object" || trimmed === "json") return "object";
    if (trimmed === "null") return "null";
    return "";
  }

  function jsonTypeOf(value) {
    if (value === null || value === undefined) return "null";
    if (typeof value === "boolean") return "boolean";
    if (typeof value === "number") return Number.isInteger(value) ? "integer" : "number";
    if (typeof value === "string") return "string";
    if (Array.isArray(value)) return "array";
    if (isVariant(value)) return "variant";
    if (typeof value === "object") return "object";
    return typeof value;
  }

  function maldaTypeName(value) {
    if (value === null || value === undefined) return "Null";
    if (typeof value === "boolean") return "Boolean";
    if (typeof value === "number") return Number.isInteger(value) ? "Integer" : "Float";
    if (typeof value === "string") return "String";
    if (Array.isArray(value)) return "Array";
    if (isVariant(value)) return "Variant";
    if (typeof value === "function") return "Function";
    if (typeof value === "object") return "Object";
    return "String";
  }

  function typeMismatch(path, expected, value) {
    return path + " must be " + expected + ", got " + maldaTypeName(value) + ".";
  }

  function validateAgainstType(typeName, value, path) {
    path = path || "$";
    const trimmed = coerceToString(typeName).trim();
    if (trimmed.endsWith("[]")) {
      if (!Array.isArray(value)) {
        return typeMismatch(path, "array", value);
      }
      const elementType = trimmed.slice(0, -2).trim();
      for (let i = 0; i < value.length; i++) {
        const inner = validateAgainstType(elementType, value[i], path + "[" + i + "]");
        if (inner) return inner;
      }
      return "";
    }

    const primitive = normalizePrimitive(trimmed);
    if (primitive) {
      const actual = jsonTypeOf(value);
      if (primitive === "number") {
        return actual === "number" || actual === "integer" ? "" : typeMismatch(path, "number", value);
      }
      if (primitive === "integer") {
        return actual === "integer" ? "" : typeMismatch(path, "integer", value);
      }
      if (primitive === actual) return "";
      return typeMismatch(path, primitive, value);
    }

    if (Object.prototype.hasOwnProperty.call(schemaRegistry, trimmed)) {
      return validateObjectSchema(schemaRegistry[trimmed], value, path);
    }

    if (Object.prototype.hasOwnProperty.call(sumTypeRegistry, trimmed)) {
      if (!isVariant(value) && !isObject(value)) {
        return path + " must be a JSON object with a sum-type tag.";
      }
      const ctors = sumTypeRegistry[trimmed];
      const tag = isVariant(value) ? value.tag : (value && value.tag);
      if (typeof tag !== "string") {
        return path + ".tag is required and must be a string constructor name.";
      }
      if (!findSumConstructor(ctors, tag)) {
        return path + ".tag '" + tag + "' is not a known constructor. Expected one of: " + sumConstructorTags(ctors).join(", ") + ".";
      }
      return "";
    }

    return "Unknown schema field type '" + trimmed + "'. Use a Tier-0 JSON type (string, int, float, bool, array, object), a declared schema name, or a declared sum type.";
  }

  function validateObjectSchema(fields, value, path) {
    path = path || "$";
    if (!isObject(value)) {
      return typeMismatch(path, "object", value);
    }
    for (let i = 0; i < fields.length; i++) {
      const field = fields[i];
      const fieldPath = path + "." + field.name;
      const hasKey = objectHasKey(value, field.name);
      const fieldValue = hasKey ? value[field.name] : null;
      if (fieldValue === null || fieldValue === undefined) {
        if (field.required) return fieldPath + " is required.";
        continue;
      }
      const inner = validateAgainstType(field.type, fieldValue, fieldPath);
      if (inner) return inner;
    }
    return "";
  }

  function resolveSchemaArgument(schemaArg) {
    if (typeof schemaArg === "string") {
      if (Object.prototype.hasOwnProperty.call(schemaRegistry, schemaArg)) {
        return { kind: "object", fields: schemaRegistry[schemaArg], name: schemaArg };
      }
      if (Object.prototype.hasOwnProperty.call(sumTypeRegistry, schemaArg)) {
        return { kind: "sum", name: schemaArg };
      }
      throw new Error("Unknown schema '" + schemaArg + "'.");
    }
    throw new Error("validate() expects a schema object or a registered schema or sum-type name.");
  }

  function normalizeSumConstructors(raw) {
    if (!Array.isArray(raw)) return [];
    return raw.map(function (item) {
      if (typeof item === "string") return { tag: item, params: [] };
      const tag = coerceToString(item && item.tag);
      const params = Array.isArray(item && item.params)
        ? item.params.map(function (name) { return coerceToString(name); })
        : [];
      return { tag: tag, params: params };
    });
  }

  function findSumConstructor(ctors, tag) {
    for (let i = 0; i < ctors.length; i++) {
      if (ctors[i].tag === tag) return ctors[i];
    }
    return null;
  }

  function sumConstructorTags(ctors) {
    return ctors.map(function (ctor) { return ctor.tag; });
  }

  function objectPayloadForConstructor(value, ctor) {
    if (ctor.params.length > 0) {
      return ctor.params.map(function (name) {
        return objectHasKey(value, name) ? value[name] : null;
      });
    }
    return Object.keys(value).filter(function (key) {
      return key !== "tag";
    }).map(function (key) {
      return value[key];
    });
  }

  const schemaStdLib = {
    register(name, fields) {
      schemaRegistry[coerceToString(name)] = Array.isArray(fields) ? fields.slice() : [];
      return null;
    },
    registerSumType(name, constructors) {
      sumTypeRegistry[coerceToString(name)] = normalizeSumConstructors(constructors);
      return null;
    },
    validate(schemaArg, value) {
      const resolved = resolveSchemaArgument(schemaArg);
      let error = "";
      if (resolved.kind === "object") {
        error = validateObjectSchema(resolved.fields, value);
      } else {
        error = validateAgainstType(resolved.name, value);
      }
      if (!error) {
        return markDict({ ok: true, data: value, error: null });
      }
      return markDict({ ok: false, data: null, error: error });
    },
    asVariant(typeName, value) {
      if (arguments.length !== 2) {
        throw new Error("asVariant() expects 2 arguments: (typeName, value)");
      }
      const name = coerceToString(typeName);
      if (Object.prototype.hasOwnProperty.call(schemaRegistry, name) &&
          !Object.prototype.hasOwnProperty.call(sumTypeRegistry, name)) {
        throw new Error("asVariant() expects a sum type; '" + name + "' is not a sum type.");
      }
      if (!Object.prototype.hasOwnProperty.call(sumTypeRegistry, name)) {
        throw new Error("Unknown schema '" + name + "'.");
      }
      const ctors = sumTypeRegistry[name];
      if (isVariant(value)) {
        if (!findSumConstructor(ctors, value.tag)) {
          throw new Error("asVariant() failed: $.tag '" + value.tag + "' is not a known constructor. Expected one of: " + sumConstructorTags(ctors).join(", ") + ".");
        }
        return value;
      }
      if (!isObject(value)) {
        throw new Error("asVariant() failed: $ must be a JSON object with a sum-type tag.");
      }
      const tag = value.tag;
      if (typeof tag !== "string") {
        throw new Error("asVariant() failed: $.tag is required and must be a string constructor name.");
      }
      const ctor = findSumConstructor(ctors, tag);
      if (!ctor) {
        throw new Error("asVariant() failed: $.tag '" + tag + "' is not a known constructor. Expected one of: " + sumConstructorTags(ctors).join(", ") + ".");
      }
      return variant(tag, objectPayloadForConstructor(value, ctor));
    }
  };

  function parseJson(value, schemaRef) {
    if (arguments.length < 2) {
      throw new Error("parseJson() expects 2 arguments (value, schemaRef) and optional options object. For a plain JSON reader use parseJSON(text).");
    }
    const parsed = parseJSON(coerceToString(value));
    const result = schemaStdLib.validate(schemaRef, parsed);
    if (isTruthy(result.ok)) {
      return result.data;
    }
    throw new Error("parseJson() validation failed after 1 attempt(s) for schema '" + coerceToString(schemaRef) + "'. Last error: " + coerceToString(result.error));
  }

  function nowBuiltin() {
    return Date.now();
  }

  function pad2(value) {
    return String(value).padStart(2, "0");
  }

  function formatDateBuiltin(timestamp, format) {
    const ms = coerceToFloat(timestamp);
    const date = new Date(ms);
    if (Number.isNaN(date.getTime())) {
      throw new Error("formatDate() timestamp must be a number");
    }
    const pattern = format === null || format === undefined ? "yyyy-MM-dd HH:mm:ss" : coerceToString(format);
    const utc = {
      yyyy: String(date.getUTCFullYear()),
      MM: pad2(date.getUTCMonth() + 1),
      dd: pad2(date.getUTCDate()),
      HH: pad2(date.getUTCHours()),
      mm: pad2(date.getUTCMinutes()),
      ss: pad2(date.getUTCSeconds())
    };
    return pattern
      .replace(/yyyy/g, utc.yyyy)
      .replace(/MM/g, utc.MM)
      .replace(/dd/g, utc.dd)
      .replace(/HH/g, utc.HH)
      .replace(/mm/g, utc.mm)
      .replace(/ss/g, utc.ss);
  }

  function parseDateBuiltin(text) {
    if (typeof text !== "string") {
      throw new Error("parseDate() expects a string argument");
    }
    const parsed = Date.parse(text);
    if (Number.isNaN(parsed)) {
      throw new Error("parseDate() could not parse date string: " + text);
    }
    return parsed;
  }

  function addDaysBuiltin(timestamp, days) {
    return coerceToFloat(timestamp) + (coerceToFloat(days) * 86400000);
  }

  function addHoursBuiltin(timestamp, hours) {
    return coerceToFloat(timestamp) + (coerceToFloat(hours) * 3600000);
  }

  function readEnv(name) {
    if (typeof process === "undefined" || !process.env) {
      return null;
    }
    const key = coerceToString(name);
    if (!Object.prototype.hasOwnProperty.call(process.env, key)) {
      return null;
    }
    const value = process.env[key];
    return value === undefined ? null : String(value);
  }

  function getEnvBuiltin(name) {
    return readEnv(name);
  }

  function getEnvOrBuiltin(name, fallback) {
    const value = readEnv(name);
    if (value === null) {
      return fallback === undefined ? "" : fallback;
    }
    return value;
  }

  function hasEnvBuiltin(name) {
    return readEnv(name) !== null;
  }

  const withinStack = [];

  function withinEnter(ms, name) {
    const deadline = Date.now() + Math.max(0, coerceToInt(ms));
    withinStack.push({ deadline: deadline, name: coerceToString(name || "Function") });
    return withinStack.length;
  }

  function withinLeave() {
    if (withinStack.length > 0) withinStack.pop();
    return null;
  }

  function withinCheck(name) {
    if (withinStack.length === 0) return;
    const top = withinStack[withinStack.length - 1];
    if (Date.now() <= top.deadline) return;
    const label = name ? "Function '" + name + "'" : (top.name ? "Function '" + top.name + "'" : "Function");
    throw new Error(label + " exceeded @within bound.");
  }

  function withinRun(ms, name, fn) {
    withinEnter(ms, name);
    let finished = false;
    try {
      const result = fn();
      if (result && typeof result.then === "function") {
        const timeoutMs = Math.max(0, coerceToInt(ms));
        const timeout = new Promise((_, reject) => {
          setTimeout(() => {
            try {
              withinCheck(name);
              reject(new Error("Function '" + coerceToString(name) + "' exceeded @within bound."));
            } catch (error) {
              reject(error);
            }
          }, timeoutMs);
        });
        return Promise.race([
          Promise.resolve(result).then((value) => {
            withinCheck(name);
            return value;
          }),
          timeout
        ]).finally(() => {
          if (!finished) {
            finished = true;
            withinLeave();
          }
        });
      }
      withinCheck(name);
      return result;
    } finally {
      if (!finished) {
        finished = true;
        withinLeave();
      }
    }
  }

  const withinStdLib = {
    enter: withinEnter,
    leave: withinLeave,
    check: withinCheck,
    run: withinRun
  };

  function headersToObject(headers) {
    const result = {};
    if (!headers || typeof headers.forEach !== "function") return markDict(result);
    headers.forEach((value, key) => {
      result[key] = value;
    });
    return markDict(result);
  }

  function appendQuery(url, queryParams) {
    if (!isObject(queryParams)) return coerceToString(url);
    const parts = [];
    Object.keys(queryParams).forEach((key) => {
      if (key === "__maldaDict") return;
      parts.push(encodeURIComponent(key) + "=" + encodeURIComponent(coerceToString(queryParams[key])));
    });
    if (parts.length === 0) return coerceToString(url);
    const base = coerceToString(url);
    return base + (base.indexOf("?") >= 0 ? "&" : "?") + parts.join("&");
  }

  async function httpRequest(method, url, body, headers, queryParams) {
    withinCheck();
    if (typeof fetch !== "function") {
      throw new Error(method + " requires fetch()");
    }
    const init = { method: method, headers: {} };
    if (isObject(headers)) {
      Object.keys(headers).forEach((key) => {
        if (key === "__maldaDict") return;
        init.headers[key] = coerceToString(headers[key]);
      });
    }
    if (body !== undefined && body !== null && method !== "GET" && method !== "DELETE") {
      if (typeof body === "string") {
        init.body = body;
      } else {
        init.body = toJSON(body);
        if (!init.headers["Content-Type"] && !init.headers["content-type"]) {
          init.headers["Content-Type"] = "application/json";
        }
      }
    }
    try {
      const response = await fetch(appendQuery(url, queryParams), init);
      const text = await response.text();
      let parsedBody = text;
      const contentType = response.headers && response.headers.get ? (response.headers.get("content-type") || "") : "";
      if (contentType.indexOf("json") >= 0 && text) {
        try {
          parsedBody = parseJSON(text);
        } catch (_error) {
          parsedBody = text;
        }
      }
      return markDict({
        status: response.status,
        statusText: response.statusText || "",
        ok: response.ok,
        headers: headersToObject(response.headers),
        body: parsedBody
      });
    } catch (error) {
      return markDict({
        error: error && error.message ? error.message : String(error),
        ok: false,
        status: 0
      });
    }
  }

  const httpStdLib = {
    get(url, headers, queryParams) {
      return httpRequest("GET", url, null, headers, queryParams);
    },
    post(url, body, headers, queryParams) {
      return httpRequest("POST", url, body, headers, queryParams);
    },
    put(url, body, headers, queryParams) {
      return httpRequest("PUT", url, body, headers, queryParams);
    },
    delete(url, headers, queryParams) {
      return httpRequest("DELETE", url, null, headers, queryParams);
    },
    patch(url, body, headers, queryParams) {
      return httpRequest("PATCH", url, body, headers, queryParams);
    }
  };

  // The compiler leaves the `ui` / `game` / `three` / `glsl` areas out of the runtime it writes beside a program
  // that does not use them (`// @malda-runtime-area` markers); the member then names what is missing.
  function missingRuntimeArea(area) {
    return new Proxy({}, {
      get(_target, member) {
        if (typeof member === "symbol" || member === "then") return undefined;
        throw new Error(`malda-js-runtime.js was written without the '${area}' area (${area}.${String(member)}). ` +
          "Recompile the program that uses it into this folder, or copy the full runtime.");
      }
    });
  }

  // buf.*: fixed-size numeric buffers are typed arrays (float64 / float32 / int32 / uint8), with
  // the interpreter's rules (MaldaLang/BuiltIns/TypedBufferInstance.cs): an index out of range is
  // an error on read and on write, a written value must be a number, and binary reads and writes
  // are little-endian. Messages match the interpreter word for word.
  const BUF_MAX_LENGTH = 268435456;
  const BUF_BINARY_TYPES = "int8, uint8, int16, uint16, int32, uint32, float32, or float64";

  function bufArity(name, args, min, max, signature) {
    if (args.length >= min && args.length <= max) return;
    const plural = (count) => (count === 1 ? "argument" : "arguments");
    const suffix = signature ? ": (" + signature + ")" : "";
    const described = min === max ? min + " " + plural(min) + suffix : min + "-" + max + " arguments" + suffix;
    throw new Error(name + "() expects " + described);
  }

  function bufKindName(value) {
    if (value instanceof Float64Array) return "float64";
    if (value instanceof Float32Array) return "float32";
    if (value instanceof Int32Array) return "int32";
    if (value instanceof Uint8Array) return "uint8";
    return null;
  }

  function isBuffer(value) {
    // isView first: one cheap test for every non-buffer value on the getIndex / setIndex paths.
    return ArrayBuffer.isView(value) && bufKindName(value) !== null;
  }

  function bufValueLabel(value) {
    if (typeof value === "string") return "a string";
    if (typeof value === "boolean") return "a bool";
    if (value === null || value === undefined) return "null";
    if (Array.isArray(value)) return "an array";
    return "an object";
  }

  function bufRequireNumber(buffer, value) {
    if (typeof value !== "number") {
      throw new Error("A " + bufKindName(buffer) + " buffer holds numbers, not " + bufValueLabel(value) + ".");
    }
    return value;
  }

  function bufIndex(buffer, index) {
    const i = arrayIndex(index);
    if (i < 0 || i >= buffer.length) {
      throw new Error("Buffer index " + i + " is out of range (length " + buffer.length + ").");
    }
    return i;
  }

  function bufNoMember() {
    return new Error("A buffer has a fixed length and no array methods (append, map, ...). Use buf.toArray(b) for an array.");
  }

  function bufRequire(name, value) {
    if (!isBuffer(value)) throw new Error("buf." + name + "() expects a buffer.");
    return value;
  }

  function bufRequireBytes(value) {
    if (!(value instanceof Uint8Array)) {
      throw new Error("Expected a bytes buffer (buf.bytes), got a " + bufKindName(value) + " buffer.");
    }
    return value;
  }

  function bufInteger(name, value) {
    if (typeof value !== "number" || !Number.isInteger(value)) {
      throw new Error("buf." + name + "() expects an integer offset.");
    }
    return value;
  }

  const BUF_CONSTRUCTORS = { float64: Float64Array, float32: Float32Array, int32: Int32Array, uint8: Uint8Array, bytes: Uint8Array };

  function bufCreate(name, Ctor) {
    return (...args) => {
      bufArity(name, args, 1, 1, "length");
      const length = args[0];
      if (typeof length !== "number" || !Number.isInteger(length) || length < 0 || length > BUF_MAX_LENGTH) {
        throw new Error("buf." + name + "() length must be an integer from 0 to " + BUF_MAX_LENGTH + ".");
      }
      return new Ctor(length);
    };
  }

  function bufBinary(name, args) {
    const bytes = bufRequireBytes(bufRequire(name, args[0]));
    const offset = bufInteger(name, args[1]);
    const type = typeof args[2] === "string" ? args[2] : "";
    const sizes = { int8: 1, uint8: 1, int16: 2, uint16: 2, int32: 4, uint32: 4, float32: 4, float64: 8 };
    const size = sizes[type];
    if (size === undefined) throw new Error("buf binary type must be " + BUF_BINARY_TYPES + ".");
    if (offset < 0 || offset + size > bytes.length) {
      throw new Error("buf." + name + "() of " + type + " at offset " + offset + " is outside the buffer (length " + bytes.length + ").");
    }
    return { view: new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength), offset, type };
  }

  const bufStdLib = {
    float64: bufCreate("float64", Float64Array),
    float32: bufCreate("float32", Float32Array),
    int32: bufCreate("int32", Int32Array),
    bytes: bufCreate("bytes", Uint8Array),
    from(...args) {
      bufArity("from", args, 1, 2, "values, kind?");
      const kind = args.length > 1 ? args[1] : "float64";
      const Ctor = typeof kind === "string" && Object.prototype.hasOwnProperty.call(BUF_CONSTRUCTORS, kind) ? BUF_CONSTRUCTORS[kind] : null;
      if (!Ctor) throw new Error("buf.from() kind must be \"float64\", \"float32\", \"int32\" or \"uint8\".");
      const source = args[0];
      if (isBuffer(source)) return Ctor.from(source);
      if (!Array.isArray(source)) throw new Error("buf.from() expects an array or a buffer.");
      const result = new Ctor(source.length);
      for (let i = 0; i < source.length; i++) result[i] = bufRequireNumber(result, source[i]);
      return result;
    },
    toArray(...args) {
      bufArity("toArray", args, 1, 1, "buffer");
      return Array.from(bufRequire("toArray", args[0]));
    },
    kind(...args) {
      bufArity("kind", args, 1, 1, "buffer");
      return bufKindName(bufRequire("kind", args[0]));
    },
    slice(...args) {
      bufArity("slice", args, 2, 3, "buffer, start, end?");
      const buffer = bufRequire("slice", args[0]);
      const start = bufInteger("slice", args[1]);
      const end = args.length > 2 && args[2] !== null && args[2] !== undefined ? bufInteger("slice", args[2]) : buffer.length;
      if (start < 0 || end < start || end > buffer.length) {
        throw new Error("buf.slice range " + start + ".." + end + " is outside the buffer (length " + buffer.length + ").");
      }
      return buffer.slice(start, end);
    },
    fill(...args) {
      bufArity("fill", args, 2, 2, "buffer, value");
      const buffer = bufRequire("fill", args[0]);
      return buffer.fill(bufRequireNumber(buffer, args[1]));
    },
    // Moved, not copied, the next time it crosses a @worker() actor boundary.
    transfer(...args) {
      bufArity("transfer", args, 1, 1, "buffer");
      return actorsRuntime.markTransfer(bufRequire("transfer", args[0]));
    },
    readAt(...args) {
      bufArity("readAt", args, 3, 3, "bytes, offset, type");
      const { view, offset, type } = bufBinary("readAt", args);
      switch (type) {
        case "int8": return view.getInt8(offset);
        case "uint8": return view.getUint8(offset);
        case "int16": return view.getInt16(offset, true);
        case "uint16": return view.getUint16(offset, true);
        case "int32": return view.getInt32(offset, true);
        case "uint32": return view.getUint32(offset, true);
        case "float32": return view.getFloat32(offset, true);
        default: return view.getFloat64(offset, true);
      }
    },
    writeAt(...args) {
      bufArity("writeAt", args, 4, 4, "bytes, offset, type, value");
      const { view, offset, type } = bufBinary("writeAt", args);
      const value = args[3];
      if (typeof value !== "number") throw new Error("buf.writeAt() value must be a number.");
      switch (type) {
        case "int8": case "uint8": view.setUint8(offset, value); break;
        case "int16": case "uint16": view.setUint16(offset, value, true); break;
        case "int32": case "uint32": view.setUint32(offset, value, true); break;
        case "float32": view.setFloat32(offset, value, true); break;
        default: view.setFloat64(offset, value, true); break;
      }
      return args[0];
    },
    fromUtf8(...args) {
      bufArity("fromUtf8", args, 1, 1, "text");
      if (typeof args[0] !== "string") throw new Error("buf.fromUtf8() expects a string.");
      return new TextEncoder().encode(args[0]);
    },
    toUtf8(...args) {
      bufArity("toUtf8", args, 1, 1, "bytes");
      return new TextDecoder().decode(bufRequireBytes(bufRequire("toUtf8", args[0])));
    },
    fromBase64(...args) {
      bufArity("fromBase64", args, 1, 1, "text");
      const text = args[0];
      if (typeof text !== "string") throw new Error("buf.fromBase64() expects a string.");
      if (!/^[A-Za-z0-9+/]*={0,2}$/.test(text) || text.length % 4 !== 0) {
        throw new Error("buf.fromBase64() text is not valid base64.");
      }
      const binary = atob(text);
      const bytes = new Uint8Array(binary.length);
      for (let i = 0; i < binary.length; i++) bytes[i] = binary.charCodeAt(i);
      return bytes;
    },
    toBase64(...args) {
      bufArity("toBase64", args, 1, 1, "bytes");
      const bytes = bufRequireBytes(bufRequire("toBase64", args[0]));
      let binary = "";
      for (let i = 0; i < bytes.length; i += 0x8000) {
        binary += String.fromCharCode.apply(null, bytes.subarray(i, i + 0x8000));
      }
      return btoa(binary);
    }
  };

  // `import js …` (JavaScript interop). The generated program calls import() itself, so a
  // relative specifier resolves against the program file, not this runtime; these helpers
  // name the specifier in failures and check named exports.
  const jsInteropRuntime = {
    async importModule(load, specifier) {
      try {
        return await load();
      } catch (error) {
        const detail = error && error.message ? error.message : String(error);
        throw new Error(`import js "${specifier}" failed: ${detail}`);
      }
    },
    requireExport(moduleNamespace, name, specifier) {
      if (moduleNamespace !== null && typeof moduleNamespace === "object") {
        if (name in moduleNamespace) {
          return moduleNamespace[name];
        }
        // A CommonJS module whose exports Node could not list statically: the names are
        // still on module.exports, which import() exposes as `default`.
        const exportsObject = moduleNamespace.default;
        if (exportsObject !== null && (typeof exportsObject === "object" || typeof exportsObject === "function") &&
            name in exportsObject) {
          return exportsObject[name];
        }
      }
      throw new Error(`import js "${specifier}" has no export '${name}'.`);
    }
  };

  const runtime = {
    coerceToInt,
    intBuiltin,
    coerceToFloat,
    coerceToString,
    formatValue,
    add,
    isTruthy,
    equals,
    variant,
    isVariant,
    variantTag,
    variantPayload,
    markDict,
    typeOf: typeOfBuiltin,
    isTag: isTagBuiltin,
    isNumber: isNumberBuiltin,
    all: allBuiltin,
    errorBuiltin,
    throwMalda,
    unwrapMaldaException,
    arrayAppend,
    getMemberNullSafe,
    getIndexNullSafe,
    getIndex,
    bufGet,
    bufSet,
    incrementIndex,
    setIndex,
    divide,
    modulo,
    nullCoalesce,
    matchPattern,
    pushDeferFrame,
    registerDefer,
    runAndPopDeferFrame,
    disposeResource,
    getArray,
    isObject,
    objectHasKey,
    rangeBuiltin,
    joinBuiltin,
    sortBuiltin,
    toIntOr: toIntOrBuiltin,
    toIntOrNull: toIntOrNullBuiltin,
    formatNumber: formatNumberBuiltin,
    isString: isStringBuiltin,
    isArray: isArrayBuiltin,
    isObjectBuiltin,
    toCsv: toCsvBuiltin,
    reverse: reverseBuiltin,
    urlEncode: urlEncodeBuiltin,
    urlDecode: urlDecodeBuiltin,
    assert: assertBuiltin,
    assertEq: assertEqBuiltin,
    assertNeq: assertNeqBuiltin,
    assertThrows: assertThrowsBuiltin,
    expect: expectBuiltin,
    callArrayMethod,
    callDictMethod,
    parseJSON,
    parseJson,
    toJSON,
    now: nowBuiltin,
    formatDate: formatDateBuiltin,
    parseDate: parseDateBuiltin,
    addDays: addDaysBuiltin,
    addHours: addHoursBuiltin,
    getEnv: getEnvBuiltin,
    getEnvOr: getEnvOrBuiltin,
    hasEnv: hasEnvBuiltin,
    math: mathStdLib,
    nn: nnStdLib,
    str: strStdLib,
    io: ioStdLib,
    schema: schemaStdLib,
    within: withinStdLib,
    js: jsInteropRuntime,
    buf: bufStdLib,
    http: httpStdLib,
    result: resultStdLib,
    option: optionStdLib,
    grounded: groundedStdLib,
    cap: capStdLib,
    runProperty: runPropertyBuiltin,
    actors: actorsRuntime,
    builtins: {
      print: ioPrint,
      println: ioPrint,
      sleep(milliseconds) {
        const ms = Math.max(0, coerceToInt(milliseconds));
        withinCheck();
        return new Promise((resolve, reject) => {
          setTimeout(() => {
            try {
              withinCheck();
              resolve(null);
            } catch (error) {
              reject(error);
            }
          }, ms);
        });
      },
      random() {
        return randomBuiltin();
      },
      randomInt(minValue, maxValue) {
        return randomIntBuiltin(minValue, maxValue);
      },
      randomFloat(minValue, maxValue) {
        return randomFloatBuiltin(minValue, maxValue);
      }
    },
    dom: {
      query(selector, root) {
        const scopedRoot = root ? resolveElement(root) : document;
        if (!scopedRoot || typeof scopedRoot.querySelector !== "function") {
          return null;
        }
        return scopedRoot.querySelector(coerceToString(selector));
      },
      create(tagName) {
        if (typeof document === "undefined") {
          throw new Error("mlRuntime.dom.create requires a browser document.");
        }
        return document.createElement(coerceToString(tagName));
      },
      append(parent, child) {
        const parentNode = resolveElement(parent);
        if (!parentNode || !child) return child || null;
        parentNode.appendChild(child);
        return child;
      },
      clear(target) {
        const node = resolveElement(target);
        if (!node) return null;
        if ("replaceChildren" in node) {
          node.replaceChildren();
        } else {
          node.innerHTML = "";
        }
        return null;
      },
      setText(target, text) {
        const node = resolveElement(target);
        if (!node) return null;
        node.textContent = coerceToString(text);
        return null;
      },
      html(target, markup) {
        const node = resolveElement(target);
        if (!node) return null;
        node.innerHTML = coerceToString(markup);
        return null;
      },
      on(target, eventName, handler, options) {
        const node = resolveElement(target);
        if (!node || typeof node.addEventListener !== "function" || typeof handler !== "function") {
          return null;
        }
        node.addEventListener(coerceToString(eventName), handler, options || undefined);
        return null;
      },
      off(target, eventName, handler, options) {
        const node = resolveElement(target);
        if (!node || typeof node.removeEventListener !== "function" || typeof handler !== "function") {
          return null;
        }
        node.removeEventListener(coerceToString(eventName), handler, options || undefined);
        return null;
      },
      queryAll(selector, root) {
        const scopedRoot = root ? resolveElement(root) : document;
        if (!scopedRoot || typeof scopedRoot.querySelectorAll !== "function") {
          return [];
        }
        return Array.from(scopedRoot.querySelectorAll(coerceToString(selector)));
      },
      remove(target) {
        const node = resolveElement(target);
        if (node && node.parentNode) node.parentNode.removeChild(node);
        return null;
      },
      // attr(el, name) reads an attribute (null when absent); attr(el, name, value) sets it, and a
      // null value removes it.
      attr(target, name, value) {
        const node = resolveElement(target);
        if (!node) return null;
        const attribute = coerceToString(name);
        if (arguments.length < 3) {
          return node.hasAttribute(attribute) ? node.getAttribute(attribute) : null;
        }
        if (value === null || value === undefined) {
          node.removeAttribute(attribute);
        } else {
          node.setAttribute(attribute, coerceToString(value));
        }
        return null;
      },
      addClass(target, ...names) {
        const node = resolveElement(target);
        if (node) node.classList.add(...names.map(coerceToString));
        return null;
      },
      removeClass(target, ...names) {
        const node = resolveElement(target);
        if (node) node.classList.remove(...names.map(coerceToString));
        return null;
      },
      // Returns whether the element has the class afterwards; force true / false adds / removes.
      toggleClass(target, name, force) {
        const node = resolveElement(target);
        if (!node) return false;
        return force === undefined || force === null
          ? node.classList.toggle(coerceToString(name))
          : node.classList.toggle(coerceToString(name), isTruthy(force));
      },
      hasClass(target, name) {
        const node = resolveElement(target);
        return !!node && node.classList.contains(coerceToString(name));
      },
      // style(el, "width") reads the computed value; style(el, "width", "10px") sets one property
      // (null removes it); style(el, { width: "10px", "--accent": "red" }) sets several.
      style(target, nameOrValues, value) {
        const node = resolveElement(target);
        if (!node) return null;
        const set = (property, propertyValue) => {
          const cssName = property.startsWith("--") ? property : property.replace(/[A-Z]/g, (c) => "-" + c.toLowerCase());
          if (propertyValue === null || propertyValue === undefined) node.style.removeProperty(cssName);
          else node.style.setProperty(cssName, coerceToString(propertyValue));
        };
        if (nameOrValues && typeof nameOrValues === "object") {
          for (const property of Object.keys(nameOrValues)) {
            if (property !== "__maldaDict") set(property, nameOrValues[property]);
          }
          return null;
        }
        const property = coerceToString(nameOrValues);
        if (arguments.length < 3) {
          const cssName = property.startsWith("--") ? property : property.replace(/[A-Z]/g, (c) => "-" + c.toLowerCase());
          return typeof getComputedStyle === "function" ? getComputedStyle(node).getPropertyValue(cssName) : node.style.getPropertyValue(cssName);
        }
        set(property, value);
        return null;
      },
      focus(target) {
        const node = resolveElement(target);
        if (node && typeof node.focus === "function") node.focus();
        return null;
      },
      blur(target) {
        const node = resolveElement(target);
        if (node && typeof node.blur === "function") node.blur();
        return null;
      },
      rect(target) {
        const node = resolveElement(target);
        if (!node || typeof node.getBoundingClientRect !== "function") return null;
        const r = node.getBoundingClientRect();
        return { x: r.x, y: r.y, width: r.width, height: r.height, top: r.top, left: r.left, right: r.right, bottom: r.bottom };
      },
      // Pointer capture: a drag started on the element keeps sending it pointermove / pointerup
      // when the pointer leaves it.
      capturePointer(target, pointerId) {
        const node = resolveElement(target);
        if (node && typeof node.setPointerCapture === "function") node.setPointerCapture(coerceToInt(pointerId));
        return null;
      },
      releasePointer(target, pointerId) {
        const node = resolveElement(target);
        if (node && typeof node.releasePointerCapture === "function" && node.hasPointerCapture(coerceToInt(pointerId))) {
          node.releasePointerCapture(coerceToInt(pointerId));
        }
        return null;
      },
      // "Ctrl+Shift+K" for a keyboard event (modifiers in that order, letters upper case).
      keyCombo(event) {
        if (!event || typeof event.key !== "string") return "";
        const keys = [];
        if (event.ctrlKey) keys.push("Ctrl");
        if (event.altKey) keys.push("Alt");
        if (event.shiftKey) keys.push("Shift");
        if (event.metaKey) keys.push("Meta");
        if (!["Control", "Alt", "Shift", "Meta"].includes(event.key)) {
          const code = typeof event.code === "string" ? /^(?:Key([A-Z])|Digit([0-9]))$/.exec(event.code) : null;
          keys.push(code ? code[1] || code[2] : event.key === " " ? "Space" : event.key.length === 1 ? event.key.toUpperCase() : event.key);
        }
        return keys.join("+");
      },
      // Calls handler({ width, height }) whenever the element's size changes; returns a function
      // that stops watching.
      onResize(target, handler) {
        const node = resolveElement(target);
        if (!node || typeof handler !== "function" || typeof ResizeObserver !== "function") {
          return () => null;
        }
        const observer = new ResizeObserver((entries) => {
          const box = entries[entries.length - 1].contentRect;
          handler({ width: box.width, height: box.height });
        });
        observer.observe(node);
        return () => {
          observer.disconnect();
          return null;
        };
      },
      // Drag and drop: dragData(event) reads the dragged text (null when there is none);
      // dragData(event, value) sets it in a dragstart handler.
      dragData(event, value) {
        const transfer = event && event.dataTransfer;
        if (!transfer) return null;
        if (arguments.length >= 2) {
          transfer.setData("text/plain", coerceToString(value));
          return null;
        }
        const text = transfer.getData("text/plain");
        return text === "" ? null : text;
      },
      // Clipboard: both return a Promise (awaited by the compiler) and need a page the user acted on.
      async copyText(text) {
        if (typeof navigator === "undefined" || !navigator.clipboard) throw new Error("dom.copyText() needs a browser clipboard.");
        await navigator.clipboard.writeText(coerceToString(text));
        return null;
      },
      async readText() {
        if (typeof navigator === "undefined" || !navigator.clipboard) throw new Error("dom.readText() needs a browser clipboard.");
        return await navigator.clipboard.readText();
      }
    },
    // @malda-runtime-area ui
    // ui.* local mode: the server-driven UI model (MaldaLang/Runtime/UI/UiSession.cs) run in the
    // page. Sessions, envelopes, events, lifecycle hooks and messages keep the host's shapes and
    // rules, so the same program runs on the interpreter with UIHost and here with no host. The
    // diff, hash and DOM patching come from malda-ui-client.js (MaldaUiCore / MaldaUiDom), loaded
    // before this file in the page (data-ui-mode="local") or found beside it under Node.
    ui: (() => {
      const PROTOCOL_VERSION = "1.1";
      // UiControlSpecRegistry: the events each control accepts (others are an error) and the
      // props it requires; a type that is not listed accepts any prop.
      const controlEvents = {
        row: [], column: [], stack: [], spacer: [], panel: [], drawer: [], tabs: [], accordion: [], breadcrumbs: [],
        text: [], heading: [], image: [], icon: [],
        button: ["onClick"],
        textField: ["onChange", "onInput"], textArea: ["onChange", "onInput"],
        checkbox: ["onChange"], switch: ["onChange"], select: ["onChange"], radioGroup: ["onChange"],
        slider: ["onChange", "onInput"], datePicker: ["onChange", "onInput"],
        form: ["onSubmit"], field: [], list: [], table: [],
        dataGrid: ["onRowClick", "onSelectionChange", "onSort", "onFilter", "onPageChange", "onViewportChange", "onDragStart", "onDragOver", "onDrop", "onDragEnd"],
        treeView: ["onNodeSelect", "onNodeToggle", "onNodeExpand", "onNodeCollapse", "onNodeActivate", "onLoadChildren", "onDragStart", "onDragOver", "onDrop", "onDragEnd"],
        paginator: ["onChange"], emptyState: [], badge: [], alert: [], progress: [],
        modal: ["onClose"], toast: ["onClose"], skeleton: [], spinner: [], errorBoundary: [],
        slot: [], splitPane: ["onResize"], menuBar: ["onSelect"], contextMenu: ["onSelect"],
        commandPalette: ["onSelect", "onClose"], shortcuts: [], propertyGrid: ["onChange"],
        canvas: ["onClick", "onPointerDown", "onPointerMove", "onPointerUp", "onWheel"], hostSlot: [],
        when: [], choose: [], each: []
      };
      const requiredProps = { text: ["value"], heading: ["value"] };
      // UiPropSanitizer: the props a node keeps. on* only for known events, never srcdoc /
      // formaction, URL props only where the control's spec lists them and with a safe scheme,
      // style without url( / expression( / script.
      const eventProps = new Set([
        "onClick", "onChange", "onInput", "onSubmit", "onClose", "onFocus", "onBlur",
        "onRowClick", "onSelectionChange", "onSort", "onFilter", "onPageChange", "onViewportChange",
        "onNodeSelect", "onNodeToggle", "onNodeExpand", "onNodeCollapse", "onNodeActivate", "onLoadChildren",
        "onDragStart", "onDragOver", "onDrop", "onDragEnd",
        "onSelect", "onResize", "onPointerDown", "onPointerMove", "onPointerUp", "onWheel"
      ]);
      const urlProps = new Set(["href", "src", "srcset", "action", "poster", "background", "cite", "data", "codebase", "ping", "manifest", "xlink:href"]);
      const urlPropsByType = { image: ["src"], form: ["action"] };
      const unsafeCss = ["\\", "url(", "image-set(", "expression(", "javascript:", "vbscript:", "@import", "behavior:", "-moz-binding"];

      function isSafeUrl(url) {
        const normalized = url.replace(/[\t\n\r]/g, "").replace(/^[\x00-\x20]+|[\x00-\x20]+$/g, "");
        const scheme = /^([A-Za-z][A-Za-z0-9+.-]*):/.exec(normalized);
        return !scheme || ["http", "https", "mailto", "tel"].includes(scheme[1].toLowerCase());
      }

      function isSafeCss(css) {
        const compact = css.replace(/\/\*[\s\S]*?\*\//g, "").replace(/\s+/g, "").toLowerCase();
        return !unsafeCss.some((token) => compact.includes(token));
      }

      function isSafeProp(type, name, value) {
        if (!/^[A-Za-z][A-Za-z0-9_:.-]*$/.test(name) || /^(srcdoc|formaction)$/i.test(name)) return false;
        if (/^on/i.test(name)) return eventProps.has(name);
        if (urlProps.has(name.toLowerCase())) {
          if (!(urlPropsByType[type] || []).includes(name) || typeof value !== "string") return false;
          return name.toLowerCase() === "srcset"
            ? value.split(",").every((candidate) => isSafeUrl(candidate.trim().split(" ")[0]))
            : isSafeUrl(value);
        }
        if (name.toLowerCase() === "style") {
          if (typeof value === "string") return isSafeCss(value);
          if (isPlainObject(value)) {
            return Object.keys(value).every((key) => isSafeCss(key) && (typeof value[key] !== "string" || isSafeCss(value[key])));
          }
        }
        return true;
      }
      const builders = [
        "row", "column", "stack", "spacer", "panel", "text", "heading", "image", "icon",
        "button", "textField", "checkbox", "select", "slider", "datePicker", "list", "table",
        "alert", "progress", "modal", "form", "field", "textArea", "radioGroup", "switch",
        "tabs", "accordion", "breadcrumbs", "drawer", "dataGrid", "treeView", "paginator", "emptyState", "badge",
        "toast", "skeleton", "spinner", "errorBoundary", "slot",
        "splitPane", "menuBar", "contextMenu", "commandPalette", "shortcuts", "propertyGrid", "canvas", "hostSlot"
      ];
      const sessions = new Map();
      // componentId (scope::id) → Map of key → value: ui.state / getState / setState.
      const componentState = new Map();

      function isPlainObject(value) {
        if (value === null || typeof value !== "object" || Array.isArray(value) || isBuffer(value) || isVariant(value)) return false;
        const proto = Object.getPrototypeOf(value);
        return proto === null || proto === Object.prototype;
      }

      function copyEntries(value) {
        const copy = {};
        for (const name of Object.keys(value)) {
          if (name !== "__maldaDict") copy[name] = value[name];
        }
        return copy;
      }

      function textNode(value) {
        return { type: "text", props: { value: formatValue(value) }, children: [] };
      }

      // UiFrameworkInstance.BuildNode: props first, then the children as one array or as the
      // remaining arguments; a child that is not a node becomes a text node.
      function buildNode(type, args) {
        const props = args.length > 0 && isPlainObject(args[0]) ? copyEntries(args[0]) : {};
        const rawChildren = args.length > 1 && Array.isArray(args[1]) ? args[1] : Array.prototype.slice.call(args, 1);
        const node = { type, props, children: rawChildren.map((child) => isPlainObject(child) ? child : textNode(child)) };
        if (typeof props.key === "string") node.key = props.key;
        return node;
      }

      // UiNode.FromRuntimeValue: a fresh copy of the tree, checked against the control specs.
      function normalize(value) {
        if (!isPlainObject(value)) throw new Error("UI node must be an object.");
        if (typeof value.type !== "string") throw new Error("UI node object must include string property 'type'.");
        const node = { type: value.type };
        if (typeof value.key === "string" && value.key.trim() !== "") node.key = value.key;
        node.props = {};
        if (isPlainObject(value.props)) {
          for (const name of Object.keys(value.props)) {
            if (name !== "__maldaDict" && isSafeProp(node.type, name, value.props[name])) node.props[name] = value.props[name];
          }
        }
        node.children = Array.isArray(value.children) ? value.children.map(normalize) : [];
        const events = controlEvents[node.type];
        if (events) {
          for (const name of requiredProps[node.type] || []) {
            if (!Object.prototype.hasOwnProperty.call(node.props, name)) throw new Error(`ui.${node.type}() missing required prop '${name}'.`);
          }
          for (const name of Object.keys(node.props)) {
            if (name.startsWith("on") && !events.includes(name)) throw new Error(`ui.${node.type}() does not support event '${name}'.`);
          }
        }
        return node;
      }

      function client() {
        if (global.MaldaUiCore && global.MaldaUiDom) return global;
        if (typeof require === "function") {
          const env = typeof process !== "undefined" && process.env ? process.env.MALDA_UI_CLIENT_PATH : null;
          for (const candidate of [env, "./malda-ui-client.js"]) {
            if (!candidate) continue;
            try {
              const loaded = require(candidate);
              if (loaded && loaded.MaldaUiCore) return loaded;
            } catch (_) {
              // try the next place
            }
          }
        }
        throw new Error("ui.* needs malda-ui-client.js: load it before malda-js-runtime.js " +
          "(<script src=\"./malda-ui-client.js\" data-ui-mode=\"local\"></script>) or keep it beside the runtime.");
      }

      function nowUtc() {
        // DateTime.ToString("O"): seven fractional digits.
        return new Date().toISOString().replace(/\.(\d{3})Z$/, ".$10000Z");
      }

      function randomId() {
        const cryptoApi = typeof crypto !== "undefined" ? crypto : null;
        if (cryptoApi && typeof cryptoApi.randomUUID === "function") return cryptoApi.randomUUID().replace(/-/g, "");
        return Date.now().toString(16) + Math.floor(Math.random() * 1e12).toString(16);
      }

      function sessionIdOf(value) {
        return typeof value === "string" ? value : "default";
      }

      function session(id) {
        let state = sessions.get(id);
        if (!state) {
          state = {
            id, tree: null, revision: 0, nextOut: 1, expectedIn: 1, events: [], hooks: new Map(),
            maxPatchCount: 4096, maxPayloadBytes: 256 * 1024, maxQueue: 2048,
            dropped: 0, unreported: 0, stale: 0, answersEventId: null, lastAccess: nowUtc(),
            waiters: [], view: null
          };
          sessions.set(id, state);
        }
        state.lastAccess = nowUtc();
        return state;
      }

      function collectComponentIds(root) {
        const ids = new Set();
        const visit = (node) => {
          const componentId = node.props.componentId;
          if (typeof componentId === "string") {
            if (componentId.trim() !== "") ids.add(componentId);
          } else if (typeof node.key === "string" && node.key.trim() !== "") {
            ids.add(node.key);
          }
          node.children.forEach(visit);
        };
        if (root) visit(root);
        return ids;
      }

      function ordered(ids) {
        return Array.from(ids).sort((a, b) => (a < b ? -1 : a > b ? 1 : 0));
      }

      function lifecycle(s, eventName, componentId, payload) {
        const registered = s.hooks.get(eventName);
        if (!registered || !registered.has(componentId)) return;
        enqueue(s, { type: "lifecycle", targetPath: "/", payload: { componentId, eventName, payload: payload ?? null } });
      }

      function enqueue(s, event) {
        if (s.events.length >= s.maxQueue) {
          // Backpressure: drop the oldest event; the next pull reports it as an `overflow` event.
          s.events.shift();
          s.dropped++;
          s.unreported++;
        }
        s.events.push(Object.assign({ eventId: null, targetType: null, targetKey: null, createdUtc: nowUtc() }, event));
        const waiters = s.waiters.splice(0);
        waiters.forEach((wake) => wake());
      }

      // EnqueueUiEvent: an `error` event also fires the component's onError hook.
      function enqueueUiEvent(s, event, eventId) {
        const type = typeof event.type === "string" ? event.type : "event";
        const targetPath = typeof event.targetPath === "string" ? event.targetPath : "/";
        const payload = event.payload === undefined ? null : event.payload;
        const text = (name) => (typeof event[name] === "string" ? event[name] : null);
        const targetKey = text("targetKey");
        enqueue(s, {
          type, targetPath, payload,
          eventId: eventId ?? text("eventId"),
          targetType: text("targetType"),
          targetKey: targetKey !== null && targetKey.trim() !== "" ? targetKey : null
        });
        if (type.toLowerCase() === "error") {
          const componentId = errorComponentId(event, payload, targetPath);
          if (componentId) lifecycle(s, "onError", componentId, payload);
        }
      }

      function errorComponentId(event, payload, targetPath) {
        const named = (value) => (typeof value === "string" && value.trim() !== "" ? value : null);
        const fromEvent = named(event.componentId);
        if (fromEvent) return fromEvent;
        if (isPlainObject(payload) && named(payload.componentId)) return payload.componentId;
        const trimmed = targetPath.replace(/^\/+|\/+$/g, "");
        if (trimmed === "") return null;
        return trimmed.slice(trimmed.lastIndexOf("/") + 1);
      }

      function targetStillMatches(s, event) {
        let node = s.tree;
        for (const segment of event.targetPath.split("/").filter(Boolean)) {
          const index = /^[+-]?\d+$/.test(segment) ? Number(segment) : -1;
          if (!node || index < 0 || index >= node.children.length) return false;
          node = node.children[index];
        }
        const key = node && typeof node.key === "string" && node.key.trim() !== "" ? node.key : null;
        return !!node && node.type === event.targetType && key === event.targetKey;
      }

      // TryDequeueEvent: an `overflow` event first after drops; events aimed at a node that a
      // render has since replaced are dropped (staleEventsDropped).
      function dequeue(s) {
        if (s.unreported > 0) {
          const dropped = s.unreported;
          s.unreported = 0;
          return { type: "overflow", targetPath: "/", payload: { dropped }, targetKey: null, createdUtc: nowUtc() };
        }
        while (s.events.length > 0) {
          const event = s.events.shift();
          if (event.eventId !== null) s.answersEventId = event.eventId;
          if (event.targetType !== null && !targetStillMatches(s, event)) {
            s.stale++;
            continue;
          }
          return event;
        }
        return null;
      }

      function eventValue(event) {
        const value = { type: event.type, targetPath: event.targetPath };
        if (event.targetKey !== null) value.targetKey = event.targetKey;
        value.payload = event.payload;
        value.createdUtc = event.createdUtc;
        return value;
      }

      function envelope(s, type, patches, baseRevision) {
        const result = {
          type, version: PROTOCOL_VERSION, sessionId: s.id, sequence: s.nextOut++, envelopeId: randomId(),
          serverTimeUtc: nowUtc(), revision: s.revision
        };
        if (baseRevision !== undefined) result.baseRevision = baseRevision;
        if (s.answersEventId !== null) result.answersEventId = s.answersEventId;
        result.patches = patches;
        result.treeHash = client().MaldaUiCore.treeHash(s.tree);
        const json = JSON.stringify(result);
        const bytes = typeof TextEncoder !== "undefined" ? new TextEncoder().encode(json).length : json.length;
        if (bytes > s.maxPayloadBytes) {
          throw new Error(`UI ${type} envelope exceeds maxPayloadBytes (${s.maxPayloadBytes} bytes). Actual: ${bytes} bytes.`);
        }
        if (type === "mount" || type === "patch") present(s, json);
        return result;
      }

      function controlEnvelope(s, type, sequence, error) {
        const result = {
          type, version: PROTOCOL_VERSION, sessionId: s.id, sequence: s.nextOut++, ackSequence: sequence,
          envelopeId: randomId(), serverTimeUtc: nowUtc()
        };
        if (error) result.error = error;
        return result;
      }

      // The page element a session draws into: [data-ui-session="<id>"], else #app.
      function containerFor(s) {
        if (typeof document === "undefined" || typeof document.querySelector !== "function") return null;
        const escaped = s.id.replace(/["\\]/g, "\\$&");
        return document.querySelector(`[data-ui-session="${escaped}"]`) || document.getElementById("app");
      }

      // Applies a mount or patch envelope to the page, as the host client does with a socket
      // message: patches touch only the nodes they name, so focus and caret survive.
      function present(s, json) {
        const container = containerFor(s);
        if (!container) return;
        const { MaldaUiDom } = client();
        if (!s.view || s.view.container !== container) {
          MaldaUiDom.installStyles(document);
          const dom = MaldaUiDom.create(document, {
            sendEvent: (type, targetPath, payload, target) => {
              const eventId = randomId();
              enqueueUiEvent(s, {
                type, targetPath, payload,
                targetType: target ? target.type : null,
                targetKey: target && target.key != null ? String(target.key) : null
              }, eventId);
              return eventId;
            },
            requestFrame: (fn) => (typeof requestAnimationFrame === "function" ? requestAnimationFrame(fn) : setTimeout(fn, 0))
          });
          s.view = { container, dom, tree: null };
          container.setAttribute("data-ui-connection", "local");
        }
        const active = document.activeElement;
        const focusPath = active && typeof active.getAttribute === "function" ? active.getAttribute("data-ui-path") : null;
        s.view.tree = s.view.dom.applyPayload(container, s.view.tree, JSON.parse(json));
        if (focusPath && !container.contains(document.activeElement)) {
          const next = container.querySelector(`[data-ui-path="${focusPath.replace(/["\\]/g, "\\$&")}"]`);
          if (next && typeof next.focus === "function") next.focus();
        }
      }

      function waitForEvent(s) {
        return new Promise((resolve) => s.waiters.push(resolve));
      }

      function snapshotOf(s) {
        return {
          sessionId: s.id, version: PROTOCOL_VERSION, nextSequence: s.nextOut, revision: s.revision,
          expectedInboundSequence: s.expectedIn, staleEventsDropped: s.stale, droppedEvents: s.dropped,
          hasTree: s.tree !== null, tree: s.tree, lastAccessUtc: s.lastAccess
        };
      }

      function resyncOf(s) {
        return envelope(s, "resync", s.tree ? [{ op: "ReplaceNode", path: "/", value: s.tree }] : []);
      }

      function mountTree(s, root) {
        s.tree = root;
        s.revision++;
        for (const componentId of ordered(collectComponentIds(root))) {
          lifecycle(s, "onInit", componentId);
          lifecycle(s, "onMount", componentId);
        }
        return envelope(s, "mount", [{ op: "ReplaceNode", path: "/", value: root }]);
      }

      function renderTree(s, next) {
        const before = collectComponentIds(s.tree);
        const after = collectComponentIds(next);
        for (const componentId of ordered(after)) lifecycle(s, "onPreRender", componentId);
        let patches = client().MaldaUiCore.diff(s.tree, next);
        if (patches.length > s.maxPatchCount) patches = [{ op: "ReplaceNode", path: "/", value: next }];
        s.tree = next;
        const baseRevision = s.revision++;
        for (const componentId of ordered(after)) {
          if (!before.has(componentId)) {
            lifecycle(s, "onMount", componentId);
            lifecycle(s, "onLoad", componentId);
          } else {
            lifecycle(s, "onUpdate", componentId);
          }
        }
        for (const componentId of ordered(before)) {
          if (!after.has(componentId)) {
            lifecycle(s, "onUnmount", componentId);
            lifecycle(s, "onDispose", componentId);
          }
        }
        return envelope(s, "patch", patches, baseRevision);
      }

      function scopedComponentId(componentId, scope) {
        return typeof scope === "string" && scope.trim() !== "" ? scope + "::" + componentId : componentId;
      }

      function stateMap(componentId) {
        let map = componentState.get(componentId);
        if (!map) {
          map = new Map();
          componentState.set(componentId, map);
        }
        return map;
      }

      function hook(name) {
        return function (componentId, sessionId) {
          if (arguments.length < 1 || arguments.length > 2 || typeof componentId !== "string") {
            throw new Error(`${name}() expects componentId and optional sessionId`);
          }
          const s = session(sessionIdOf(sessionId));
          if (!s.hooks.has(name)) s.hooks.set(name, new Set());
          s.hooks.get(name).add(componentId);
          return null;
        };
      }

      function replaceSlot(root, slotName, content) {
        if (root.type === "slot" && isPlainObject(root.props) && root.props.name === slotName) {
          return isPlainObject(content) ? content : textNode(content);
        }
        const copy = {};
        for (const name of Object.keys(root)) {
          copy[name] = name === "children" && Array.isArray(root.children)
            ? root.children.map((child) => (isPlainObject(child) ? replaceSlot(child, slotName, content) : child))
            : root[name];
        }
        return copy;
      }

      // ui.messages / ui.t (MaldaLang/Runtime/UI/UiMessages.cs): the same lookup, plural rules
      // and number format on every backend.
      const catalogs = new Map();
      let currentLocale = "en";

      function language(locale) {
        const dash = locale.search(/[-_]/);
        return dash > 0 ? locale.slice(0, dash) : locale;
      }

      function pluralCategory(locale, n) {
        const lang = language(locale).toLowerCase();
        const absolute = Math.abs(n);
        const isInteger = absolute === Math.floor(absolute);
        const i = Math.floor(absolute);
        const mod10 = i % 10;
        const mod100 = i % 100;
        const fewTail = mod10 >= 2 && mod10 <= 4 && (mod100 < 12 || mod100 > 14);
        switch (lang) {
          case "ja": case "zh": case "ko": case "th": case "vi": case "id": case "ms":
            return "other";
          case "fr":
            return i === 0 || i === 1 ? "one" : "other";
          case "pt":
            if (locale.toLowerCase() === "pt-pt") return isInteger && i === 1 ? "one" : "other";
            return i === 0 || i === 1 ? "one" : "other";
          case "ru": case "uk": case "be":
            if (!isInteger) return "other";
            if (mod10 === 1 && mod100 !== 11) return "one";
            return fewTail ? "few" : "many";
          case "pl":
            if (!isInteger) return "other";
            if (i === 1) return "one";
            return fewTail ? "few" : "many";
          case "cs": case "sk":
            if (!isInteger) return "many";
            if (i === 1) return "one";
            return i >= 2 && i <= 4 ? "few" : "other";
          default:
            return isInteger && i === 1 ? "one" : "other";
        }
      }

      const separatorCache = new Map();
      function separators(locale) {
        if (!separatorCache.has(locale)) {
          let group = ",";
          let decimal = ".";
          try {
            for (const part of new Intl.NumberFormat(locale, { useGrouping: true }).formatToParts(1234567.5)) {
              if (part.type === "group") group = part.value;
              if (part.type === "decimal") decimal = part.value;
            }
          } catch (_) {
            // unknown locale: invariant separators
          }
          separatorCache.set(locale, { group, decimal });
        }
        return separatorCache.get(locale);
      }

      function formatMessageValue(value, locale) {
        if (typeof value !== "number" || !Number.isFinite(value)) return formatValue(value);
        const { group, decimal } = separators(locale);
        const fixed = Math.abs(value).toFixed(3);
        const rounded = Number(fixed);
        const [whole, fraction] = fixed.split(".");
        const grouped = whole.replace(/\B(?=(\d{3})+(?!\d))/g, () => group);
        const decimals = fraction.replace(/0+$/, "");
        return (value < 0 && rounded !== 0 ? "-" : "") + grouped + (decimals ? decimal + decimals : "");
      }

      function selectForm(entry, key, locale, args) {
        if (typeof entry === "string") return entry;
        if (!isPlainObject(entry)) return formatValue(entry);
        const count = args && typeof args.count === "number" ? args.count : null;
        const form = (name) => (typeof entry[name] === "string" ? entry[name] : null);
        if (count !== null) {
          const exact = form("=" + String(count));
          if (exact !== null) return exact;
          const category = form(pluralCategory(locale, count));
          if (category !== null) return category;
        }
        return form("other") ?? key;
      }

      function translate(key, args) {
        const locale = currentLocale;
        let entry;
        for (const candidate of [locale, language(locale)]) {
          const catalog = catalogs.get(candidate.toLowerCase());
          if (catalog && Object.prototype.hasOwnProperty.call(catalog, key) && catalog[key] !== null && catalog[key] !== undefined) {
            entry = catalog[key];
            break;
          }
        }
        const text = entry === undefined ? key : selectForm(entry, key, locale, args);
        return text.replace(/\{(\w+)\}/g, (match, name) =>
          args && Object.prototype.hasOwnProperty.call(args, name) ? formatMessageValue(args[name], locale) : match);
      }

      const api = {
        mount(root, sessionId) {
          if (arguments.length < 1 || arguments.length > 2) throw new Error("uiMount() expects rootNode and optional sessionId");
          return mountTree(session(sessionIdOf(sessionId)), normalize(root));
        },
        mountEnvelope(root, sessionId, options) {
          if (arguments.length < 1 || arguments.length > 3) throw new Error("uiMountEnvelope() expects rootNode, optional sessionId, optional options");
          if (arguments.length === 3 && !isPlainObject(options)) throw new Error("uiMountEnvelope() options must be an object when provided");
          const tree = normalize(root);
          const id = sessionIdOf(sessionId);
          const s = session(id);
          const option = (name, fallback) => (options && Number.isInteger(options[name]) ? options[name] : fallback);
          s.maxPatchCount = Math.max(1, option("maxPatchCount", 1024));
          api.configure("maxEventQueueDepth", option("maxEventQueueDepth", 1024), id);
          const mount = mountTree(s, tree);
          return { status: 200, sessionId: id, mount, snapshot: snapshotOf(s), resync: resyncOf(s) };
        },
        render(root, sessionId) {
          if (arguments.length < 1 || arguments.length > 2) throw new Error("uiRender() expects rootNode and optional sessionId");
          return renderTree(session(sessionIdOf(sessionId)), normalize(root));
        },
        dispatchEvent(event, sessionId, sequence) {
          if (arguments.length < 1 || arguments.length > 3 || !isPlainObject(event)) {
            throw new Error("uiDispatchEvent() expects event object, optional sessionId, optional sequence");
          }
          const s = session(sessionIdOf(sessionId));
          const inbound = arguments.length === 3 && Number.isInteger(sequence) ? sequence : 0;
          if (inbound > 0) {
            if (inbound !== s.expectedIn) {
              const reason = inbound < s.expectedIn ? `duplicate_or_stale_expected_${s.expectedIn}` : `gap_expected_${s.expectedIn}`;
              return controlEnvelope(s, "nack", inbound, { code: "InvalidSequence", message: reason });
            }
            s.expectedIn++;
          }
          enqueueUiEvent(s, event);
          return inbound > 0 ? controlEnvelope(s, "ack", inbound) : null;
        },
        pullEvent(sessionId) {
          if (arguments.length > 1) throw new Error("uiPullEvent() expects optional sessionId");
          const event = dequeue(session(sessionIdOf(sessionId)));
          return event ? eventValue(event) : null;
        },
        // ui.run(state, view, update, sessionId?): mount view(state), then state = update(state,
        // event) and render view(state) for each event; update returning null ends the loop. In a
        // page the loop waits for the user's events; without one (Node) it ends on an empty queue,
        // as on a host with no browser attached.
        async run(state, view, update, sessionId) {
          if (arguments.length < 3 || arguments.length > 4) throw new Error("uiRun() expects 3-4 arguments: (state, view, update, sessionId?)");
          if (typeof view !== "function" || typeof update !== "function") {
            throw new Error("ui.run() expects view and update to be functions: ui.run(state, view, update, sessionId?)");
          }
          const s = session(sessionIdOf(sessionId));
          mountTree(s, normalize(await view(state)));
          while (true) {
            const event = dequeue(s);
            if (!event) {
              if (!containerFor(s)) return state;
              await waitForEvent(s);
              continue;
            }
            const next = await update(state, eventValue(event));
            if (next === null || next === undefined) return state;
            state = next;
            renderTree(s, normalize(await view(state)));
          }
        },
        state(componentId, key, defaultValue, scope) {
          if (arguments.length < 3 || arguments.length > 4 || typeof componentId !== "string" || typeof key !== "string") {
            throw new Error("uiState() expects componentId, key, defaultValue, optional scope");
          }
          const map = stateMap(scopedComponentId(componentId, scope));
          const existing = map.get(key);
          if (existing !== null && existing !== undefined) return existing;
          map.set(key, defaultValue);
          return defaultValue;
        },
        getState(componentId, key, defaultValue, scope) {
          if (arguments.length < 2 || arguments.length > 4 || typeof componentId !== "string" || typeof key !== "string") {
            throw new Error("uiGetState() expects componentId, key, optional defaultValue, optional scope");
          }
          const value = stateMap(scopedComponentId(componentId, scope)).get(key);
          if ((value === null || value === undefined) && arguments.length >= 3) return defaultValue;
          return value ?? null;
        },
        setState(componentId, key, value, scope) {
          if (arguments.length < 3 || arguments.length > 4 || typeof componentId !== "string" || typeof key !== "string") {
            throw new Error("uiSetState() expects componentId, key, value, optional scope");
          }
          stateMap(scopedComponentId(componentId, scope)).set(key, value);
          return value;
        },
        // State never expires in the page, so pinning has nothing to keep.
        pinState(componentId) {
          if (typeof componentId !== "string") throw new Error("uiPinState() expects componentId and optional scope");
          return null;
        },
        unpinState(componentId) {
          if (typeof componentId !== "string") throw new Error("uiUnpinState() expects componentId and optional scope");
          return null;
        },
        onInit: hook("onInit"),
        onPreRender: hook("onPreRender"),
        onLoad: hook("onLoad"),
        onDispose: hook("onDispose"),
        onMount: hook("onMount"),
        onUpdate: hook("onUpdate"),
        onUnmount: hook("onUnmount"),
        onError: hook("onError"),
        configure(setting, value, sessionId) {
          if (arguments.length < 2 || typeof setting !== "string" || !Number.isInteger(value)) {
            throw new Error("uiConfigure() expects settingName and integer value");
          }
          if (setting === "sessionTtlMs") return null; // a page's sessions live as long as the page
          const s = session(sessionIdOf(sessionId));
          switch (setting) {
            case "maxPatchCount":
              s.maxPatchCount = Math.max(1, value);
              return null;
            case "maxPayloadBytes":
              s.maxPayloadBytes = Math.max(1024, value);
              return null;
            case "maxEventQueueDepth":
              if (value < 32) throw new Error("maxQueueDepth must be >= 32");
              s.maxQueue = value;
              return null;
            default:
              throw new Error(`Unknown uiConfigure setting: ${setting}`);
          }
        },
        snapshot(sessionId) {
          if (arguments.length > 1) throw new Error("uiSnapshot() expects optional sessionId");
          return snapshotOf(session(sessionIdOf(sessionId)));
        },
        resync(sessionId) {
          if (arguments.length > 1) throw new Error("uiResync() expects optional sessionId");
          return resyncOf(session(sessionIdOf(sessionId)));
        },
        when(condition, thenNode, elseNode) {
          if (arguments.length < 2 || arguments.length > 3 || typeof condition !== "boolean") {
            throw new Error("uiWhen() expects condition, thenNode, optional elseNode");
          }
          return condition ? thenNode : arguments.length === 3 ? elseNode : null;
        },
        choose(key, cases, defaultNode) {
          if (arguments.length < 2 || arguments.length > 3 || cases === null || typeof cases !== "object" || Array.isArray(cases)) {
            throw new Error("uiChoose() expects key, casesObject, optional defaultNode");
          }
          const fallback = arguments.length === 3 ? defaultNode : null;
          if (!isPlainObject(cases)) return fallback;
          const selected = cases[formatValue(key)];
          return selected !== null && selected !== undefined ? selected : fallback;
        },
        each(items, propName) {
          if (arguments.length < 1 || arguments.length > 2 || !Array.isArray(items)) {
            throw new Error("uiEach() expects items array and optional propName (default: value)");
          }
          const name = typeof propName === "string" ? propName : "value";
          return items.map((item) => ({ type: "text", props: { [name]: item }, children: [] }));
        },
        withSlot(root, slotName, content) {
          if (arguments.length !== 3 || !isPlainObject(root) || typeof slotName !== "string") {
            throw new Error("uiWithSlot() expects rootNode, slotName, slotContent");
          }
          return replaceSlot(root, slotName, content);
        },
        messages(locale, catalog) {
          if (arguments.length < 1 || arguments.length > 2) throw new Error("uiMessages() expects 1-2 arguments: (locale, catalog?)");
          if (typeof locale !== "string" || locale.trim() === "") {
            throw new Error("ui.messages() locale must be a non-empty string, such as \"en\" or \"it-IT\".");
          }
          if (arguments.length === 2 && catalog !== null && catalog !== undefined) {
            if (!isPlainObject(catalog)) throw new Error("ui.messages() catalog must be a dict of message key → text or plural forms.");
            catalogs.set(locale.trim().toLowerCase(), copyEntries(catalog));
          }
          currentLocale = locale.trim();
          return null;
        },
        t(key, args) {
          if (arguments.length < 1 || arguments.length > 2) throw new Error("uiT() expects 1-2 arguments: (key, args?)");
          if (typeof key !== "string") throw new Error("ui.t() key must be a string.");
          if (arguments.length === 2 && args !== null && args !== undefined && !isPlainObject(args)) {
            throw new Error("ui.t() args must be a dict of placeholder values.");
          }
          return translate(key, args || null);
        },
        // For tests: the spec table and the plural rule.
        _controlEvents: controlEvents,
        _pluralCategory: pluralCategory
      };
      for (const type of builders) {
        api[type] = function () {
          return buildNode(type, arguments);
        };
      }
      return api;
    })(),
    // @malda-runtime-area-end ui
    // @malda-runtime-area game
    game: (() => {
      const state = {
        canvas: null,
        context: null,
        running: false,
        rafId: null,
        lastTimestamp: null,
        fixedAccumulator: 0,
        fixedTickMs: 1000 / 60,
        backgroundColor: "#000000",
        keysDown: new Set(),
        pendingKeyPressed: new Set(),
        pendingKeyReleased: new Set(),
        keysPressed: new Set(),
        keysReleased: new Set(),
        mouseButtonsDown: new Set(),
        pendingMousePressed: new Set(),
        pendingMouseReleased: new Set(),
        mouseButtonsPressed: new Set(),
        mouseButtonsReleased: new Set(),
        mouseX: 0,
        mouseY: 0,
        touches: new Map(),
        gamepad: createGamepadInput(),
        listenersAttached: false,
        listeners: null,
        audioContext: null,
        audioMasterGain: null,
        audioNoiseBuffer: null,
        audioPatternTimer: null,
        audioPatternState: null,
        audioActiveSources: [],
        maxConcurrentAudioSources: 32,
        audioSampleCache: new Map(),
        audioVoices: [],
        musicTrackAudio: null,
        musicTrackError: null,
        musicTrackSource: null,
        musicTrackReady: false,
        musicTrackPlaying: false,
        musicTrackVolume: 0.6,
        musicTrackLoop: true,
        pixelBuffer: null,
        cameraX: 0,
        cameraY: 0,
        cameraZoom: 1,
        cameraStack: [],
        alpha: 1,
        blend: "alpha",
        blendOp: "source-over",
        pixelated: false,
        imageCache: new Map(),
        tintCanvas: null,
        tintContext: null
      };

      const BLEND_MODES = {
        alpha: { name: "alpha", op: "source-over" },
        "source-over": { name: "alpha", op: "source-over" },
        add: { name: "add", op: "lighter" },
        lighter: { name: "add", op: "lighter" },
        multiply: { name: "multiply", op: "multiply" },
        screen: { name: "screen", op: "screen" }
      };

      function normalizeKey(key) {
        return coerceToString(key).toLowerCase();
      }

      function clampFiniteNumber(value, minValue, maxValue, fallback) {
        const numeric = toFiniteNumber(value, fallback);
        return Math.min(maxValue, Math.max(minValue, numeric));
      }

      function getAudioContextCtor() {
        if (typeof window === "undefined") return null;
        return window.AudioContext || window.webkitAudioContext || null;
      }

      function ensureAudioContext() {
        requireBrowserApi("mlRuntime.game.audioInit");
        const AudioContextCtor = getAudioContextCtor();
        if (!AudioContextCtor) {
          return null;
        }

        if (!state.audioContext || state.audioContext.state === "closed") {
          state.audioContext = new AudioContextCtor();
          state.audioMasterGain = state.audioContext.createGain();
          state.audioMasterGain.gain.value = 0.8;
          state.audioMasterGain.connect(state.audioContext.destination);
          state.audioNoiseBuffer = null;
          state.audioSampleCache = new Map();
          state.audioVoices = [];
        }

        return state.audioContext;
      }

      function registerAudioSource(sourceNode, cleanupNodeList, extra) {
        if (!sourceNode || typeof sourceNode.stop !== "function") return;

        const sourceRecord = {
          source: sourceNode,
          cleanupNodeList: Array.isArray(cleanupNodeList) ? cleanupNodeList : [],
          kind: extra && extra.kind ? extra.kind : "voice",
          url: extra && extra.url ? extra.url : null
        };
        state.audioActiveSources.push(sourceRecord);

        const cleanup = () => {
          const index = state.audioActiveSources.indexOf(sourceRecord);
          if (index >= 0) {
            state.audioActiveSources.splice(index, 1);
          }

          for (let i = 0; i < sourceRecord.cleanupNodeList.length; i++) {
            const node = sourceRecord.cleanupNodeList[i];
            if (node && typeof node.disconnect === "function") {
              try {
                node.disconnect();
              } catch (error) {
                // Ignore disconnect race conditions during cleanup.
              }
            }
          }
        };

        sourceNode.onended = cleanup;

        while (state.audioActiveSources.length > state.maxConcurrentAudioSources) {
          const oldest = state.audioActiveSources.shift();
          if (oldest && oldest.source && typeof oldest.source.stop === "function") {
            try {
              oldest.source.stop();
            } catch (error) {
              // Ignore stop errors from already-finished nodes.
            }
          }
        }
      }

      function getFetchFn() {
        if (typeof fetch === "function") return fetch;
        if (typeof window !== "undefined" && typeof window.fetch === "function") {
          return window.fetch.bind(window);
        }
        return null;
      }

      function decodeAudioBuffer(context, bytes) {
        return new Promise((resolve, reject) => {
          let settled = false;
          const ok = (buffer) => {
            if (settled) return;
            settled = true;
            resolve(buffer);
          };
          const fail = (error) => {
            if (settled) return;
            settled = true;
            reject(error || new Error("decodeAudioData failed"));
          };

          try {
            const result = context.decodeAudioData(bytes, ok, fail);
            if (result && typeof result.then === "function") {
              result.then(ok, fail);
            }
          } catch (error) {
            fail(error);
          }
        });
      }

      function resolvePlaybackRate(value) {
        const numeric = toFiniteNumber(value, 1);
        if (!(numeric > 0)) {
          return 1;
        }
        return Math.min(4, Math.max(0.25, numeric));
      }

      function setAudioParam(param, value, context, glideSec) {
        if (!param) return;
        if (glideSec > 0 && typeof param.setTargetAtTime === "function") {
          param.setTargetAtTime(value, context.currentTime, glideSec);
        } else if (typeof param.setValueAtTime === "function") {
          param.setValueAtTime(value, context.currentTime);
        } else {
          param.value = value;
        }
      }

      function audioVector(value, fallback) {
        if (!Array.isArray(value)) return fallback;
        return [
          toFiniteNumber(value[0], fallback[0]),
          toFiniteNumber(value[1], fallback[1]),
          toFiniteNumber(value[2], fallback[2])
        ];
      }

      // { position: [x, y, z], refDistance, rolloff } from play/voice options,
      // or null when the sound is not placed in the world.
      function resolveSpatial(options) {
        if (!options || typeof options !== "object" || !Array.isArray(options.position)) return null;
        return {
          position: audioVector(options.position, [0, 0, 0]),
          refDistance: clampFiniteNumber(options.refDistance, 0.01, 10000, 5),
          rolloff: clampFiniteNumber(options.rolloff, 0, 100, 1)
        };
      }

      function setPannerPosition(panner, position, context, glideSec) {
        if (panner.positionX) {
          setAudioParam(panner.positionX, position[0], context, glideSec);
          setAudioParam(panner.positionY, position[1], context, glideSec);
          setAudioParam(panner.positionZ, position[2], context, glideSec);
        } else if (typeof panner.setPosition === "function") {
          panner.setPosition(position[0], position[1], position[2]);
        }
      }

      // HRTF panner with inverse distance falloff: full volume inside
      // refDistance, then volume ~ refDistance / distance (steeper with rolloff).
      function createSpatialPanner(context, spatial) {
        if (!spatial || typeof context.createPanner !== "function") return null;
        const panner = context.createPanner();
        panner.panningModel = "HRTF";
        panner.distanceModel = "inverse";
        panner.refDistance = spatial.refDistance;
        panner.rolloffFactor = spatial.rolloff;
        panner.maxDistance = 10000;
        setPannerPosition(panner, spatial.position, context, 0);
        return panner;
      }

      function startSamplePlayback(context, buffer, url, volume, loop, pan, playbackRate, spatial) {
        if (!context || !state.audioMasterGain || !buffer) return;

        const source = context.createBufferSource();
        source.buffer = buffer;
        source.loop = !!loop;
        const rate = resolvePlaybackRate(playbackRate);
        if (source.playbackRate && typeof source.playbackRate.setValueAtTime === "function") {
          source.playbackRate.setValueAtTime(rate, context.currentTime);
        } else if (source.playbackRate) {
          source.playbackRate.value = rate;
        }
        const gain = context.createGain();
        if (gain.gain && typeof gain.gain.setValueAtTime === "function") {
          gain.gain.setValueAtTime(volume, context.currentTime);
        } else if (gain.gain) {
          gain.gain.value = volume;
        }
        source.connect(gain);
        const cleanupNodes = [gain, source];
        const spatialPanner = createSpatialPanner(context, spatial);
        if (spatialPanner) {
          gain.connect(spatialPanner);
          spatialPanner.connect(state.audioMasterGain);
          cleanupNodes.push(spatialPanner);
        } else if (typeof context.createStereoPanner === "function") {
          const panner = context.createStereoPanner();
          const panValue = clampFiniteNumber(pan, -1, 1, 0);
          if (panner.pan && typeof panner.pan.setValueAtTime === "function") {
            panner.pan.setValueAtTime(panValue, context.currentTime);
          } else if (panner.pan) {
            panner.pan.value = panValue;
          }
          gain.connect(panner);
          panner.connect(state.audioMasterGain);
          cleanupNodes.push(panner);
        } else {
          gain.connect(state.audioMasterGain);
        }
        registerAudioSource(source, cleanupNodes, { kind: "sample", url });
        source.start(context.currentTime);
      }

      function resolveSamplePlayArgs(volume, options) {
        if (volume && typeof volume === "object" && (options === undefined || options === null)) {
          const safeOptions = volume;
          return {
            volume: clampFiniteNumber(safeOptions.volume, 0, 1, 1),
            loop: !!safeOptions.loop,
            pan: clampFiniteNumber(safeOptions.pan, -1, 1, 0),
            playbackRate: resolvePlaybackRate(safeOptions.playbackRate),
            spatial: resolveSpatial(safeOptions)
          };
        }

        const safeOptions = options && typeof options === "object" ? options : {};
        return {
          volume: clampFiniteNumber(volume, 0, 1, 1),
          loop: !!safeOptions.loop,
          pan: clampFiniteNumber(safeOptions.pan, -1, 1, 0),
          playbackRate: resolvePlaybackRate(safeOptions.playbackRate),
          spatial: resolveSpatial(safeOptions)
        };
      }

      function enqueueSamplePlay(url, volume, loop, pan, playbackRate, spatial) {
        const entry = state.audioSampleCache.get(url);
        if (!entry || !Array.isArray(entry.pending)) return;
        if (entry.pending.length >= 8) return;
        entry.pending.push({ volume, loop, pan, playbackRate, spatial });
      }

      function flushPendingSamplePlays(context, url) {
        const entry = state.audioSampleCache.get(url);
        if (!entry || entry.status !== "ready" || !entry.buffer) return;
        const pending = entry.pending.splice(0, entry.pending.length);
        for (let i = 0; i < pending.length; i++) {
          startSamplePlayback(
            context,
            entry.buffer,
            url,
            pending[i].volume,
            pending[i].loop,
            pending[i].pan,
            pending[i].playbackRate,
            pending[i].spatial
          );
        }
      }

      function beginSampleDecode(context, url) {
        const fetchFn = getFetchFn();
        const entry = state.audioSampleCache.get(url);
        if (!fetchFn || !entry) {
          if (entry) {
            entry.status = "error";
            entry.pending.length = 0;
          }
          return;
        }

        Promise.resolve()
          .then(() => fetchFn(resolveAssetUrl(url)))
          .then((response) => {
            if (!response || response.ok === false) {
              throw new Error("Sample fetch failed");
            }
            if (typeof response.arrayBuffer !== "function") {
              throw new Error("Sample response is not binary");
            }
            return response.arrayBuffer();
          })
          .then((bytes) => decodeAudioBuffer(context, bytes))
          .then((buffer) => {
            const cached = state.audioSampleCache.get(url);
            if (!cached) return;
            cached.status = "ready";
            cached.buffer = buffer;
            flushPendingSamplePlays(context, url);
          })
          .catch(() => {
            const cached = state.audioSampleCache.get(url);
            if (!cached) return;
            cached.status = "error";
            cached.buffer = null;
            cached.pending.length = 0;
          });
      }

      function scheduleEnvelope(gainNode, startAt, durationSec, peakVolume) {
        const safeDuration = Math.max(0.001, durationSec);
        const attack = Math.min(0.005, safeDuration / 4);
        const release = Math.min(0.03, safeDuration / 3);
        const sustainStart = Math.min(startAt + attack, startAt + safeDuration);
        const sustainEnd = Math.max(sustainStart, startAt + safeDuration - release);
        const endAt = startAt + safeDuration;

        gainNode.gain.cancelScheduledValues(startAt);
        gainNode.gain.setValueAtTime(0, startAt);
        gainNode.gain.linearRampToValueAtTime(peakVolume, sustainStart);
        gainNode.gain.setValueAtTime(peakVolume, sustainEnd);
        gainNode.gain.linearRampToValueAtTime(0, endAt);
        return endAt + 0.01;
      }

      function scheduleToneAt(startAt, freqHz, durationMs, waveType, volume) {
        const context = ensureAudioContext();
        if (!context || !state.audioMasterGain) return null;

        const safeFreq = clampFiniteNumber(freqHz, 20, 20000, 440);
        const safeDurationMs = clampFiniteNumber(durationMs, 1, 10000, 120);
        const durationSec = safeDurationMs / 1000;
        const safeVolume = clampFiniteNumber(volume, 0, 1, 0.25);
        const requestedWave = coerceToString(waveType || "square");
        const safeWave = requestedWave === "sine" || requestedWave === "square" || requestedWave === "triangle" || requestedWave === "sawtooth"
          ? requestedWave
          : "square";

        const oscillator = context.createOscillator();
        const gain = context.createGain();
        oscillator.type = safeWave;
        oscillator.frequency.setValueAtTime(safeFreq, startAt);
        oscillator.connect(gain);
        gain.connect(state.audioMasterGain);
        const stopAt = scheduleEnvelope(gain, startAt, durationSec, safeVolume);
        registerAudioSource(oscillator, [gain, oscillator]);

        oscillator.start(startAt);
        oscillator.stop(stopAt);
        return null;
      }

      function getNoiseBuffer(context) {
        if (!state.audioNoiseBuffer || state.audioNoiseBuffer.sampleRate !== context.sampleRate) {
          const length = Math.max(1, Math.floor(context.sampleRate * 2));
          const buffer = context.createBuffer(1, length, context.sampleRate);
          const data = buffer.getChannelData(0);
          for (let i = 0; i < data.length; i++) {
            data[i] = Math.random() * 2 - 1;
          }
          state.audioNoiseBuffer = buffer;
        }
        return state.audioNoiseBuffer;
      }

      function ensureCanvasContext(apiName) {
        if (!state.canvas || !state.context) {
          throw new Error("mlRuntime.game." + apiName + " requires game.createCanvas(width, height, mountSelector?) to be called first.");
        }
        return state.context;
      }

      function currentZoom() {
        const zoom = state.cameraZoom;
        if (!(zoom > 0) || !Number.isFinite(zoom)) {
          return 1;
        }
        return zoom;
      }

      function worldX(x) {
        return (toFiniteNumber(x, 0) - state.cameraX) * currentZoom();
      }

      function worldY(y) {
        return (toFiniteNumber(y, 0) - state.cameraY) * currentZoom();
      }

      function worldSize(value, fallback) {
        return toFiniteNumber(value, fallback) * currentZoom();
      }

      function applyDrawStyle(context) {
        context.globalAlpha = state.alpha;
        context.globalCompositeOperation = state.blendOp || "source-over";
        context.imageSmoothingEnabled = !state.pixelated;
      }

      function resolveBlendMode(mode) {
        const key = coerceToString(mode).toLowerCase();
        const resolved = BLEND_MODES[key];
        if (!resolved) {
          return BLEND_MODES.alpha;
        }
        return resolved;
      }

      function resetBlend(context) {
        state.blend = "alpha";
        state.blendOp = "source-over";
        if (context) {
          context.globalCompositeOperation = "source-over";
        }
      }

      function applyPixelFilter(context, canvas) {
        if (context) {
          context.imageSmoothingEnabled = !state.pixelated;
        }
        if (canvas && canvas.style) {
          canvas.style.imageRendering = state.pixelated ? "pixelated" : "auto";
        }
      }

      function resolveImageHandle(handle) {
        if (!handle || handle.__maldaGameImage !== true) {
          return null;
        }
        return handle;
      }

      function canvasPointFromClient(clientX, clientY) {
        if (!state.canvas) {
          return { x: 0, y: 0 };
        }
        const rect = state.canvas.getBoundingClientRect();
        const displayX = toFiniteNumber(clientX, 0) - rect.left;
        const displayY = toFiniteNumber(clientY, 0) - rect.top;
        const scaleX = rect.width > 0 ? state.canvas.width / rect.width : 1;
        const scaleY = rect.height > 0 ? state.canvas.height / rect.height : 1;
        return {
          x: displayX * scaleX,
          y: displayY * scaleY
        };
      }

      function updateMousePosition(event) {
        if (!state.canvas || !event) return;
        const point = canvasPointFromClient(event.clientX, event.clientY);
        state.mouseX = point.x;
        state.mouseY = point.y;
      }

      function updateMouseFromTouch(touch) {
        if (!state.canvas || !touch) return;
        const point = canvasPointFromClient(touch.clientX, touch.clientY);
        state.mouseX = point.x;
        state.mouseY = point.y;
      }

      function upsertTouch(touch) {
        if (!touch) return;
        const id = coerceToInt(touch.identifier);
        const point = canvasPointFromClient(touch.clientX, touch.clientY);
        state.touches.set(id, { id: id, x: point.x, y: point.y });
      }

      function setMouseButtonDown(button, isDown) {
        const mouseButton = coerceToInt(button);
        if (isDown) {
          if (!state.mouseButtonsDown.has(mouseButton)) {
            state.pendingMousePressed.add(mouseButton);
            state.pendingMouseReleased.delete(mouseButton);
          }
          state.mouseButtonsDown.add(mouseButton);
        } else {
          if (state.mouseButtonsDown.has(mouseButton)) {
            state.pendingMouseReleased.add(mouseButton);
          }
          state.mouseButtonsDown.delete(mouseButton);
        }
      }

      function syncPrimaryTouchMouse(touchList) {
        const primary = touchList && touchList.length > 0 ? touchList[0] : null;
        if (primary) {
          updateMouseFromTouch(primary);
          setMouseButtonDown(0, true);
        } else {
          setMouseButtonDown(0, false);
        }
      }

      function resetKeyboardAndPointerState() {
        state.keysDown.clear();
        state.pendingKeyPressed.clear();
        state.pendingKeyReleased.clear();
        state.keysPressed.clear();
        state.keysReleased.clear();
        state.mouseButtonsDown.clear();
        state.pendingMousePressed.clear();
        state.pendingMouseReleased.clear();
        state.mouseButtonsPressed.clear();
        state.mouseButtonsReleased.clear();
        state.mouseX = 0;
        state.mouseY = 0;
        state.touches.clear();
        state.gamepad.reset();
      }

      function beginInputFrame() {
        state.keysPressed = state.pendingKeyPressed;
        state.keysReleased = state.pendingKeyReleased;
        state.pendingKeyPressed = new Set();
        state.pendingKeyReleased = new Set();

        state.mouseButtonsPressed = state.pendingMousePressed;
        state.mouseButtonsReleased = state.pendingMouseReleased;
        state.pendingMousePressed = new Set();
        state.pendingMouseReleased = new Set();

        state.gamepad.beginFrame();
      }

      function endInputFrame() {
        state.keysPressed = new Set();
        state.keysReleased = new Set();
        state.mouseButtonsPressed.clear();
        state.mouseButtonsReleased.clear();
        state.gamepad.endFrame();
      }

      function attachInputListeners() {
        if (state.listenersAttached || !state.canvas) return;

        const onKeyDown = (event) => {
          const key = normalizeKey(event && event.key);
          if (!state.keysDown.has(key)) {
            state.pendingKeyPressed.add(key);
            state.pendingKeyReleased.delete(key);
          }
          state.keysDown.add(key);
        };
        const onKeyUp = (event) => {
          const key = normalizeKey(event && event.key);
          if (state.keysDown.has(key)) {
            state.pendingKeyReleased.add(key);
          }
          state.keysDown.delete(key);
        };
        const onWindowBlur = () => {
          resetKeyboardAndPointerState();
        };
        const onMouseMove = (event) => {
          updateMousePosition(event);
        };
        const onMouseDown = (event) => {
          updateMousePosition(event);
          setMouseButtonDown(event.button, true);
        };
        const onMouseUp = (event) => {
          updateMousePosition(event);
          setMouseButtonDown(event.button, false);
        };

        const onTouchStart = (event) => {
          if (event && event.cancelable) event.preventDefault();
          const changed = (event && event.changedTouches) || [];
          for (let i = 0; i < changed.length; i++) {
            upsertTouch(changed[i]);
          }
          const active = (event && event.touches) || changed;
          for (let i = 0; i < active.length; i++) {
            upsertTouch(active[i]);
          }
          syncPrimaryTouchMouse(active);
        };
        const onTouchMove = (event) => {
          if (event && event.cancelable) event.preventDefault();
          const active = (event && event.touches) || [];
          for (let i = 0; i < active.length; i++) {
            upsertTouch(active[i]);
          }
          syncPrimaryTouchMouse(active);
        };
        const onTouchEnd = (event) => {
          const changed = (event && event.changedTouches) || [];
          for (let i = 0; i < changed.length; i++) {
            state.touches.delete(coerceToInt(changed[i] && changed[i].identifier));
          }
          const active = (event && event.touches) || [];
          if (active.length === 0) {
            state.touches.clear();
          }
          syncPrimaryTouchMouse(active);
        };
        const onTouchCancel = (event) => {
          const changed = (event && event.changedTouches) || [];
          for (let i = 0; i < changed.length; i++) {
            state.touches.delete(coerceToInt(changed[i] && changed[i].identifier));
          }
          const active = (event && event.touches) || [];
          if (active.length === 0) {
            state.touches.clear();
          }
          syncPrimaryTouchMouse(active);
        };

        window.addEventListener("keydown", onKeyDown);
        window.addEventListener("keyup", onKeyUp);
        window.addEventListener("blur", onWindowBlur);
        window.addEventListener("mousemove", onMouseMove);
        window.addEventListener("mousedown", onMouseDown);
        window.addEventListener("mouseup", onMouseUp);
        window.addEventListener("touchstart", onTouchStart, { passive: false });
        window.addEventListener("touchmove", onTouchMove, { passive: false });
        window.addEventListener("touchend", onTouchEnd, { passive: true });
        window.addEventListener("touchcancel", onTouchCancel, { passive: true });

        state.listeners = {
          onKeyDown,
          onKeyUp,
          onWindowBlur,
          onMouseMove,
          onMouseDown,
          onMouseUp,
          onTouchStart,
          onTouchMove,
          onTouchEnd,
          onTouchCancel
        };
        state.listenersAttached = true;
      }

      function detachInputListeners() {
        if (!state.listenersAttached || !state.listeners || !state.canvas) return;

        window.removeEventListener("keydown", state.listeners.onKeyDown);
        window.removeEventListener("keyup", state.listeners.onKeyUp);
        window.removeEventListener("blur", state.listeners.onWindowBlur);
        window.removeEventListener("mousemove", state.listeners.onMouseMove);
        window.removeEventListener("mousedown", state.listeners.onMouseDown);
        window.removeEventListener("mouseup", state.listeners.onMouseUp);
        window.removeEventListener("touchstart", state.listeners.onTouchStart);
        window.removeEventListener("touchmove", state.listeners.onTouchMove);
        window.removeEventListener("touchend", state.listeners.onTouchEnd);
        window.removeEventListener("touchcancel", state.listeners.onTouchCancel);

        state.listeners = null;
        state.listenersAttached = false;
      }

      function createCanvas(width, height, mountSelector) {
        requireBrowserApi("mlRuntime.game.createCanvas");
        if (state.running) {
          throw new Error("mlRuntime.game.createCanvas cannot be called while the game loop is running. Call game.stop() first.");
        }

        const canvasWidth = Math.max(1, coerceToInt(width));
        const canvasHeight = Math.max(1, coerceToInt(height));

        let mount = document.body;
        if (mountSelector !== null && mountSelector !== undefined && coerceToString(mountSelector) !== "") {
          mount = document.querySelector(coerceToString(mountSelector));
          if (!mount) {
            throw new Error("mlRuntime.game.createCanvas could not find mount target: " + coerceToString(mountSelector));
          }
        }

        detachInputListeners();
        if (state.canvas && state.canvas.parentNode) {
          state.canvas.parentNode.removeChild(state.canvas);
        }

        const canvas = document.createElement("canvas");
        canvas.width = canvasWidth;
        canvas.height = canvasHeight;
        canvas.style.touchAction = "none";
        canvas.style.display = "block";

        const context = canvas.getContext("2d");
        if (!context) {
          throw new Error("mlRuntime.game.createCanvas failed to create a CanvasRenderingContext2D.");
        }

        mount.appendChild(canvas);
        state.canvas = canvas;
        state.context = context;
        state.pixelBuffer = null;
        state.lastTimestamp = null;
        resetKeyboardAndPointerState();
        state.cameraX = 0;
        state.cameraY = 0;
        state.cameraZoom = 1;
        state.cameraStack = [];
        state.alpha = 1;
        state.pixelated = false;
        context.globalAlpha = 1;
        resetBlend(context);
        applyPixelFilter(context, canvas);
        attachInputListeners();
        return null;
      }

      function setBackground(color) {
        ensureCanvasContext("setBackground");
        state.backgroundColor = coerceToString(color || "#000000");
        return null;
      }

      function clear() {
        const context = ensureCanvasContext("clear");
        if (!state.canvas) return null;
        const previousAlpha = context.globalAlpha;
        const previousComposite = context.globalCompositeOperation;
        context.globalAlpha = 1;
        context.globalCompositeOperation = "source-over";
        if (state.backgroundColor === null || state.backgroundColor === undefined) {
          context.clearRect(0, 0, state.canvas.width, state.canvas.height);
        } else {
          context.fillStyle = coerceToString(state.backgroundColor);
          context.fillRect(0, 0, state.canvas.width, state.canvas.height);
        }
        context.globalAlpha = previousAlpha;
        context.globalCompositeOperation = previousComposite;
        return null;
      }

      function fillRect(x, y, width, height, color) {
        const context = ensureCanvasContext("fillRect");
        applyDrawStyle(context);
        context.fillStyle = coerceToString(color || "#ffffff");
        context.fillRect(
          worldX(x),
          worldY(y),
          Math.max(0, worldSize(width, 0)),
          Math.max(0, worldSize(height, 0))
        );
        return null;
      }

      function fillCircle(x, y, radius, color) {
        const context = ensureCanvasContext("fillCircle");
        applyDrawStyle(context);
        context.fillStyle = coerceToString(color || "#ffffff");
        context.beginPath();
        context.arc(
          worldX(x),
          worldY(y),
          Math.max(0, worldSize(radius, 0)),
          0,
          Math.PI * 2
        );
        context.fill();
        return null;
      }

      function strokeCircle(x, y, radius, color, lineWidth) {
        const context = ensureCanvasContext("strokeCircle");
        applyDrawStyle(context);
        context.strokeStyle = coerceToString(color || "#ffffff");
        context.lineWidth = Math.max(0, worldSize(lineWidth, 1));
        context.beginPath();
        context.arc(
          worldX(x),
          worldY(y),
          Math.max(0, worldSize(radius, 0)),
          0,
          Math.PI * 2
        );
        context.stroke();
        return null;
      }

      function getCanvasWidth() {
        ensureCanvasContext("getCanvasWidth");
        return state.canvas.width;
      }

      function getCanvasHeight() {
        ensureCanvasContext("getCanvasHeight");
        return state.canvas.height;
      }

      function setPixelated(enabled) {
        const context = ensureCanvasContext("setPixelated");
        state.pixelated = !!enabled;
        applyPixelFilter(context, state.canvas);
        return null;
      }

      function measureText(text, font) {
        const context = ensureCanvasContext("measureText");
        const previousFont = context.font;
        const resolvedFont = coerceToString(font || "16px sans-serif");
        context.font = resolvedFont;
        const label = coerceToString(text);
        let width = 0;
        let height = 0;
        try {
          if (typeof context.measureText === "function") {
            const metrics = context.measureText(label);
            width = toFiniteNumber(metrics && metrics.width, 0);
            const ascent = metrics ? toFiniteNumber(metrics.actualBoundingBoxAscent, NaN) : NaN;
            const descent = metrics ? toFiniteNumber(metrics.actualBoundingBoxDescent, NaN) : NaN;
            if (Number.isFinite(ascent) && Number.isFinite(descent)) {
              height = Math.max(0, ascent + descent);
            }
          }
        } catch (_error) {
          width = 0;
          height = 0;
        }
        if (!(height > 0)) {
          const match = resolvedFont.match(/(\d+(?:\.\d+)?)\s*px/i);
          height = match ? Math.max(0, toFiniteNumber(match[1], 16)) : 16;
        }
        context.font = previousFont;
        return { width: width, height: height };
      }

      function drawText(text, x, y, color, font) {
        const context = ensureCanvasContext("drawText");
        applyDrawStyle(context);
        context.fillStyle = coerceToString(color || "#ffffff");
        context.font = coerceToString(font || "16px sans-serif");
        const label = coerceToString(text);
        const zoom = currentZoom();
        if (zoom === 1) {
          context.fillText(label, worldX(x), worldY(y));
          return null;
        }
        context.save();
        context.translate(worldX(x), worldY(y));
        context.scale(zoom, zoom);
        context.fillText(label, 0, 0);
        context.restore();
        return null;
      }

      function setCamera(x, y) {
        ensureCanvasContext("setCamera");
        state.cameraX = toFiniteNumber(x, 0);
        state.cameraY = toFiniteNumber(y, 0);
        return null;
      }

      function followAxis(target, screen, view, world) {
        if (!(world > view)) {
          return 0;
        }
        let cam = target - screen;
        const maxCam = world - view;
        if (cam < 0) {
          cam = 0;
        }
        if (cam > maxCam) {
          cam = maxCam;
        }
        return cam;
      }

      function followCamera(targetX, targetY, viewW, viewH, worldW, worldH, options) {
        ensureCanvasContext("followCamera");
        const viewWidth = toFiniteNumber(viewW, 0);
        const viewHeight = toFiniteNumber(viewH, 0);
        const worldWidth = toFiniteNumber(worldW, 0);
        const worldHeight = toFiniteNumber(worldH, 0);
        const opts = options && typeof options === "object" ? options : {};
        const screenX = optionHas(opts, "screenX")
          ? toFiniteNumber(opts.screenX, viewWidth / 2)
          : viewWidth / 2;
        const screenY = optionHas(opts, "screenY")
          ? toFiniteNumber(opts.screenY, viewHeight / 2)
          : viewHeight / 2;
        let camX = followAxis(toFiniteNumber(targetX, 0), screenX, viewWidth, worldWidth);
        let camY = followAxis(toFiniteNumber(targetY, 0), screenY, viewHeight, worldHeight);
        if (opts.snap) {
          camX = Math.floor(camX);
          camY = Math.floor(camY);
        }
        return setCamera(camX, camY);
      }

      function getCameraX() {
        ensureCanvasContext("getCameraX");
        return state.cameraX;
      }

      function getCameraY() {
        ensureCanvasContext("getCameraY");
        return state.cameraY;
      }

      function setCameraZoom(zoom) {
        ensureCanvasContext("setCameraZoom");
        const numeric = toFiniteNumber(zoom, 1);
        if (!(numeric > 0)) {
          state.cameraZoom = 1;
        } else {
          state.cameraZoom = Math.min(100, Math.max(0.05, numeric));
        }
        return null;
      }

      function getCameraZoom() {
        ensureCanvasContext("getCameraZoom");
        return currentZoom();
      }

      function pushCamera() {
        ensureCanvasContext("pushCamera");
        state.cameraStack.push({
          x: state.cameraX,
          y: state.cameraY,
          zoom: currentZoom()
        });
        return null;
      }

      function popCamera() {
        ensureCanvasContext("popCamera");
        if (state.cameraStack.length === 0) {
          return null;
        }
        const previous = state.cameraStack.pop();
        state.cameraX = previous.x;
        state.cameraY = previous.y;
        state.cameraZoom = previous.zoom > 0 ? previous.zoom : 1;
        return null;
      }

      function screenToWorld(x, y) {
        ensureCanvasContext("screenToWorld");
        const zoom = currentZoom();
        return {
          x: toFiniteNumber(x, 0) / zoom + state.cameraX,
          y: toFiniteNumber(y, 0) / zoom + state.cameraY
        };
      }

      function worldToScreen(x, y) {
        ensureCanvasContext("worldToScreen");
        const zoom = currentZoom();
        return {
          x: (toFiniteNumber(x, 0) - state.cameraX) * zoom,
          y: (toFiniteNumber(y, 0) - state.cameraY) * zoom
        };
      }

      function setAlpha(alpha) {
        const context = ensureCanvasContext("setAlpha");
        state.alpha = clampFiniteNumber(alpha, 0, 1, 1);
        context.globalAlpha = state.alpha;
        return null;
      }

      function setBlend(mode) {
        const context = ensureCanvasContext("setBlend");
        const resolved = resolveBlendMode(mode);
        state.blend = resolved.name;
        state.blendOp = resolved.op;
        context.globalCompositeOperation = resolved.op;
        return null;
      }

      function getBlend() {
        ensureCanvasContext("getBlend");
        return state.blend || "alpha";
      }

      function drawLine(x1, y1, x2, y2, color, width) {
        const context = ensureCanvasContext("drawLine");
        applyDrawStyle(context);
        context.strokeStyle = coerceToString(color || "#ffffff");
        context.lineWidth = Math.max(0, worldSize(width, 1));
        context.beginPath();
        context.moveTo(worldX(x1), worldY(y1));
        context.lineTo(worldX(x2), worldY(y2));
        context.stroke();
        return null;
      }

      function strokeRect(x, y, width, height, color, lineWidth) {
        const context = ensureCanvasContext("strokeRect");
        applyDrawStyle(context);
        context.strokeStyle = coerceToString(color || "#ffffff");
        context.lineWidth = Math.max(0, worldSize(lineWidth, 1));
        context.strokeRect(
          worldX(x),
          worldY(y),
          Math.max(0, worldSize(width, 0)),
          Math.max(0, worldSize(height, 0))
        );
        return null;
      }

      function loadImage(url) {
        requireBrowserApi("mlRuntime.game.loadImage");
        const source = coerceToString(url);
        if (source === "") {
          return {
            __maldaGameImage: true,
            url: "",
            ready: false,
            image: null,
            width: 0,
            height: 0
          };
        }

        const cached = state.imageCache.get(source);
        if (cached) {
          return cached;
        }

        const handle = {
          __maldaGameImage: true,
          url: source,
          ready: false,
          image: null,
          width: 0,
          height: 0
        };
        state.imageCache.set(source, handle);

        const ImageCtor = typeof global.Image === "function" ? global.Image : null;
        if (!ImageCtor) {
          return handle;
        }

        try {
          const img = new ImageCtor();
          img.onload = function () {
            handle.image = img;
            handle.width = img.naturalWidth || img.width || 0;
            handle.height = img.naturalHeight || img.height || 0;
            handle.ready = handle.width > 0 && handle.height > 0;
          };
          img.onerror = function () {
            handle.ready = false;
            handle.image = null;
          };
          img.src = resolveAssetUrl(source);
        } catch (_error) {
          handle.ready = false;
          handle.image = null;
        }

        return handle;
      }

      function imageIsReady(handle) {
        const record = resolveImageHandle(handle);
        return !!(record && record.ready && record.image);
      }

      function imageWidth(handle) {
        const record = resolveImageHandle(handle);
        if (!record || !record.ready || !record.image) {
          return 0;
        }
        return record.width;
      }

      function imageHeight(handle) {
        const record = resolveImageHandle(handle);
        if (!record || !record.ready || !record.image) {
          return 0;
        }
        return record.height;
      }

      function drawImage(handle, x, y, width, height) {
        const context = ensureCanvasContext("drawImage");
        const record = resolveImageHandle(handle);
        if (!record || !record.ready || !record.image) {
          return null;
        }

        const destWidth = width === undefined || width === null
          ? record.width
          : Math.max(0, toFiniteNumber(width, 0));
        const destHeight = height === undefined || height === null
          ? record.height
          : Math.max(0, toFiniteNumber(height, 0));
        if (destWidth <= 0 || destHeight <= 0) {
          return null;
        }

        applyDrawStyle(context);
        try {
          context.drawImage(record.image, worldX(x), worldY(y), worldSize(destWidth, 0), worldSize(destHeight, 0));
        } catch (_error) {
          // Decode races and detached bitmaps are ignored on the hot path.
        }
        return null;
      }

      function drawImageRect(handle, sx, sy, sw, sh, dx, dy, dw, dh) {
        const context = ensureCanvasContext("drawImageRect");
        const record = resolveImageHandle(handle);
        if (!record || !record.ready || !record.image) {
          return null;
        }

        const sourceWidth = Math.max(0, toFiniteNumber(sw, 0));
        const sourceHeight = Math.max(0, toFiniteNumber(sh, 0));
        if (sourceWidth <= 0 || sourceHeight <= 0) {
          return null;
        }

        const destWidth = dw === undefined || dw === null
          ? sourceWidth
          : Math.max(0, toFiniteNumber(dw, 0));
        const destHeight = dh === undefined || dh === null
          ? sourceHeight
          : Math.max(0, toFiniteNumber(dh, 0));
        if (destWidth <= 0 || destHeight <= 0) {
          return null;
        }

        applyDrawStyle(context);
        try {
          context.drawImage(
            record.image,
            toFiniteNumber(sx, 0),
            toFiniteNumber(sy, 0),
            sourceWidth,
            sourceHeight,
            worldX(dx),
            worldY(dy),
            worldSize(destWidth, 0),
            worldSize(destHeight, 0)
          );
        } catch (_error) {
          // Decode races and detached bitmaps are ignored on the hot path.
        }
        return null;
      }

      function optionHas(options, key) {
        if (!options || typeof options !== "object") {
          return false;
        }
        if (!Object.prototype.hasOwnProperty.call(options, key)) {
          return false;
        }
        const value = options[key];
        return !(value === undefined || value === null);
      }

      function optionNumber(options, key, fallback) {
        if (!optionHas(options, key)) {
          return fallback;
        }
        return toFiniteNumber(options[key], fallback);
      }

      function optionTint(options) {
        if (!optionHas(options, "tint")) {
          return null;
        }
        const color = coerceToString(options.tint);
        return color === "" ? null : color;
      }

      function ensureTintContext() {
        if (state.tintContext) {
          return state.tintContext;
        }
        if (typeof document === "undefined" || typeof document.createElement !== "function") {
          return null;
        }
        const canvas = document.createElement("canvas");
        if (!canvas || typeof canvas.getContext !== "function") {
          return null;
        }
        const context = canvas.getContext("2d");
        if (!context) {
          return null;
        }
        state.tintCanvas = canvas;
        state.tintContext = context;
        return context;
      }

      function prepareTintedImage(record, sourceX, sourceY, sourceWidth, sourceHeight, destWidth, destHeight, tint, tintFill) {
        const tintContext = ensureTintContext();
        if (!tintContext || !state.tintCanvas || !record || !record.image) {
          return null;
        }

        const pixelW = Math.max(1, Math.ceil(Math.abs(destWidth)));
        const pixelH = Math.max(1, Math.ceil(Math.abs(destHeight)));
        if (state.tintCanvas.width !== pixelW) {
          state.tintCanvas.width = pixelW;
        }
        if (state.tintCanvas.height !== pixelH) {
          state.tintCanvas.height = pixelH;
        }

        tintContext.globalAlpha = 1;
        tintContext.globalCompositeOperation = "source-over";
        tintContext.imageSmoothingEnabled = !state.pixelated;
        tintContext.clearRect(0, 0, pixelW, pixelH);
        tintContext.drawImage(record.image, sourceX, sourceY, sourceWidth, sourceHeight, 0, 0, pixelW, pixelH);
        tintContext.globalCompositeOperation = tintFill ? "source-in" : "multiply";
        tintContext.fillStyle = tint;
        tintContext.fillRect(0, 0, pixelW, pixelH);
        if (!tintFill) {
          tintContext.globalCompositeOperation = "destination-in";
          tintContext.drawImage(record.image, sourceX, sourceY, sourceWidth, sourceHeight, 0, 0, pixelW, pixelH);
        }
        tintContext.globalCompositeOperation = "source-over";
        return state.tintCanvas;
      }

      function drawImageEx(handle, x, y, options) {
        const context = ensureCanvasContext("drawImageEx");
        const record = resolveImageHandle(handle);
        if (!record || !record.ready || !record.image) {
          return null;
        }

        const opts = options && typeof options === "object" ? options : {};
        const hasSource =
          optionHas(opts, "sx") ||
          optionHas(opts, "sy") ||
          optionHas(opts, "sw") ||
          optionHas(opts, "sh");

        const sourceX = hasSource ? optionNumber(opts, "sx", 0) : 0;
        const sourceY = hasSource ? optionNumber(opts, "sy", 0) : 0;
        const sourceWidth = hasSource
          ? Math.max(0, optionNumber(opts, "sw", record.width))
          : record.width;
        const sourceHeight = hasSource
          ? Math.max(0, optionNumber(opts, "sh", record.height))
          : record.height;
        if (sourceWidth <= 0 || sourceHeight <= 0) {
          return null;
        }

        const destWidth = optionHas(opts, "w")
          ? Math.max(0, optionNumber(opts, "w", 0))
          : sourceWidth;
        const destHeight = optionHas(opts, "h")
          ? Math.max(0, optionNumber(opts, "h", 0))
          : sourceHeight;
        if (destWidth <= 0 || destHeight <= 0) {
          return null;
        }

        const originX = optionNumber(opts, "ox", 0);
        const originY = optionNumber(opts, "oy", 0);
        const angle = optionNumber(opts, "angle", 0);
        const flipX = !!opts.flipX;
        const flipY = !!opts.flipY;
        const scaleX = flipX ? -1 : 1;
        const scaleY = flipY ? -1 : 1;
        const needsRotate = angle !== 0;
        const needsScale = scaleX !== 1 || scaleY !== 1;
        const screenW = worldSize(destWidth, 0);
        const screenH = worldSize(destHeight, 0);
        const tint = optionTint(opts);
        const tintFill = !!opts.tintFill;
        let blitImage = record.image;
        let blitSx = sourceX;
        let blitSy = sourceY;
        let blitSw = sourceWidth;
        let blitSh = sourceHeight;
        if (tint) {
          const tinted = prepareTintedImage(
            record,
            sourceX,
            sourceY,
            sourceWidth,
            sourceHeight,
            screenW,
            screenH,
            tint,
            tintFill
          );
          if (tinted) {
            blitImage = tinted;
            blitSx = 0;
            blitSy = 0;
            blitSw = tinted.width;
            blitSh = tinted.height;
          }
        }

        applyDrawStyle(context);
        try {
          context.save();
          context.translate(worldX(x), worldY(y));
          if (needsRotate) {
            context.rotate(angle);
          }
          if (needsScale) {
            context.scale(scaleX, scaleY);
          }
          context.drawImage(
            blitImage,
            blitSx,
            blitSy,
            blitSw,
            blitSh,
            -worldSize(originX, 0),
            -worldSize(originY, 0),
            screenW,
            screenH
          );
          context.restore();
        } catch (_error) {
          try {
            context.restore();
          } catch (_restoreError) {
            // Decode races and detached bitmaps are ignored on the hot path.
          }
        }
        return null;
      }

      function clampByte(value) {
        const numberValue = toFiniteNumber(value, 0);
        if (numberValue <= 0) return 0;
        if (numberValue >= 255) return 255;
        return (numberValue + 0.5) | 0;
      }

      function packedPixelLength(pixels) {
        if (pixels == null) return 0;
        if (typeof pixels.length === "number") return pixels.length;
        return 0;
      }

      function allocateImageData(width, height) {
        const safeWidth = Math.max(1, coerceToInt(width));
        const safeHeight = Math.max(1, coerceToInt(height));
        if (typeof ImageData === "function") {
          try {
            return new ImageData(safeWidth, safeHeight);
          } catch (_error) {
            // Fall through to createImageData / plain buffer.
          }
        }
        if (state.context && typeof state.context.createImageData === "function") {
          return state.context.createImageData(safeWidth, safeHeight);
        }
        return {
          width: safeWidth,
          height: safeHeight,
          data: new Uint8ClampedArray(safeWidth * safeHeight * 4)
        };
      }

      function fillPixelBufferData(buffer, r, g, b, a) {
        const data = buffer.data;
        const red = clampByte(r);
        const green = clampByte(g);
        const blue = clampByte(b);
        const alpha = clampByte(a);
        for (let i = 0; i < data.length; i += 4) {
          data[i] = red;
          data[i + 1] = green;
          data[i + 2] = blue;
          data[i + 3] = alpha;
        }
      }

      function ensurePixelBuffer(apiName) {
        ensureCanvasContext(apiName);
        if (!state.pixelBuffer) {
          state.pixelBuffer = allocateImageData(state.canvas.width, state.canvas.height);
          fillPixelBufferData(state.pixelBuffer, 0, 0, 0, 255);
        }
        return state.pixelBuffer;
      }

      function copyPackedPixels(buffer, pixels) {
        const width = buffer.width;
        const height = buffer.height;
        const expectedRgb = width * height * 3;
        const expectedRgba = width * height * 4;
        const length = packedPixelLength(pixels);
        if (length !== expectedRgb && length !== expectedRgba) {
          throw new Error(
            "mlRuntime.game.blitPixels expected a packed RGB array of length " +
            expectedRgb + " or RGBA array of length " + expectedRgba +
            " (canvas " + width + "x" + height + "), got length " + length + "."
          );
        }

        const data = buffer.data;
        if (length === expectedRgba) {
          for (let i = 0; i < expectedRgba; i++) {
            data[i] = clampByte(pixels[i]);
          }
          return;
        }

        let source = 0;
        for (let i = 0; i < expectedRgba; i += 4) {
          data[i] = clampByte(pixels[source]);
          data[i + 1] = clampByte(pixels[source + 1]);
          data[i + 2] = clampByte(pixels[source + 2]);
          data[i + 3] = 255;
          source += 3;
        }
      }

      function createPixelBuffer(width, height) {
        ensureCanvasContext("createPixelBuffer");
        const bufferWidth = width === null || width === undefined
          ? state.canvas.width
          : Math.max(1, coerceToInt(width));
        const bufferHeight = height === null || height === undefined
          ? state.canvas.height
          : Math.max(1, coerceToInt(height));
        state.pixelBuffer = allocateImageData(bufferWidth, bufferHeight);
        fillPixelBufferData(state.pixelBuffer, 0, 0, 0, 255);
        return { width: bufferWidth, height: bufferHeight };
      }

      function setPixel(x, y, r, g, b, a) {
        const buffer = ensurePixelBuffer("setPixel");
        const px = coerceToInt(x);
        const py = coerceToInt(y);
        if (px < 0 || py < 0 || px >= buffer.width || py >= buffer.height) {
          return null;
        }
        const offset = (py * buffer.width + px) * 4;
        buffer.data[offset] = clampByte(r);
        buffer.data[offset + 1] = clampByte(g);
        buffer.data[offset + 2] = clampByte(b);
        buffer.data[offset + 3] = a === null || a === undefined ? 255 : clampByte(a);
        return null;
      }

      function blitPixels(pixels, destX, destY) {
        const context = ensureCanvasContext("blitPixels");
        const buffer = ensurePixelBuffer("blitPixels");
        if (pixels !== null && pixels !== undefined) {
          copyPackedPixels(buffer, pixels);
        }
        const x = destX === null || destX === undefined ? 0 : coerceToInt(destX);
        const y = destY === null || destY === undefined ? 0 : coerceToInt(destY);
        context.putImageData(buffer, x, y);
        return null;
      }

      function overlapRect(x1, y1, w1, h1, x2, y2, w2, h2) {
        const ax = toFiniteNumber(x1, 0);
        const ay = toFiniteNumber(y1, 0);
        const aw = toFiniteNumber(w1, 0);
        const ah = toFiniteNumber(h1, 0);
        const bx = toFiniteNumber(x2, 0);
        const by = toFiniteNumber(y2, 0);
        const bw = toFiniteNumber(w2, 0);
        const bh = toFiniteNumber(h2, 0);
        if (aw <= 0 || ah <= 0 || bw <= 0 || bh <= 0) {
          return false;
        }
        return ax <= bx + bw && bx <= ax + aw && ay <= by + bh && by <= ay + ah;
      }

      function overlapCircle(x1, y1, r1, x2, y2, r2) {
        const ax = toFiniteNumber(x1, 0);
        const ay = toFiniteNumber(y1, 0);
        const ar = toFiniteNumber(r1, 0);
        const bx = toFiniteNumber(x2, 0);
        const by = toFiniteNumber(y2, 0);
        const br = toFiniteNumber(r2, 0);
        if (ar <= 0 || br <= 0) {
          return false;
        }
        const dx = bx - ax;
        const dy = by - ay;
        const limit = ar + br;
        return (dx * dx + dy * dy) <= (limit * limit);
      }

      function pointInRect(px, py, x, y, w, h) {
        const pointX = toFiniteNumber(px, 0);
        const pointY = toFiniteNumber(py, 0);
        const rectX = toFiniteNumber(x, 0);
        const rectY = toFiniteNumber(y, 0);
        const rectW = toFiniteNumber(w, 0);
        const rectH = toFiniteNumber(h, 0);
        if (rectW <= 0 || rectH <= 0) {
          return false;
        }
        return pointX >= rectX && pointX <= rectX + rectW && pointY >= rectY && pointY <= rectY + rectH;
      }

      function pointInCircle(px, py, x, y, r) {
        const pointX = toFiniteNumber(px, 0);
        const pointY = toFiniteNumber(py, 0);
        const centerX = toFiniteNumber(x, 0);
        const centerY = toFiniteNumber(y, 0);
        const radius = toFiniteNumber(r, 0);
        if (radius <= 0) {
          return false;
        }
        const dx = pointX - centerX;
        const dy = pointY - centerY;
        return (dx * dx + dy * dy) <= (radius * radius);
      }

      function sweepHit(hit, t, nx, ny, x, y) {
        return { hit: hit, t: t, nx: nx, ny: ny, x: x, y: y };
      }

      function sweepAxisTimes(pos, size, vel, otherPos, otherSize) {
        if (vel === 0) {
          const overlapping = pos < otherPos + otherSize && otherPos < pos + size;
          if (!overlapping) {
            return { enter: Number.POSITIVE_INFINITY, exit: Number.NEGATIVE_INFINITY };
          }
          return { enter: Number.NEGATIVE_INFINITY, exit: Number.POSITIVE_INFINITY };
        }
        let enterDist;
        let exitDist;
        if (vel > 0) {
          enterDist = otherPos - (pos + size);
          exitDist = (otherPos + otherSize) - pos;
        } else {
          enterDist = (otherPos + otherSize) - pos;
          exitDist = otherPos - (pos + size);
        }
        return { enter: enterDist / vel, exit: exitDist / vel };
      }

      function sweepRect(x, y, w, h, dx, dy, ox, oy, ow, oh) {
        const ax = toFiniteNumber(x, 0);
        const ay = toFiniteNumber(y, 0);
        const aw = toFiniteNumber(w, 0);
        const ah = toFiniteNumber(h, 0);
        const adx = toFiniteNumber(dx, 0);
        const ady = toFiniteNumber(dy, 0);
        const bx = toFiniteNumber(ox, 0);
        const by = toFiniteNumber(oy, 0);
        const bw = toFiniteNumber(ow, 0);
        const bh = toFiniteNumber(oh, 0);
        const endX = ax + adx;
        const endY = ay + ady;

        if (aw <= 0 || ah <= 0 || bw <= 0 || bh <= 0) {
          return sweepHit(false, 1, 0, 0, endX, endY);
        }

        const overlapX = Math.min(ax + aw, bx + bw) - Math.max(ax, bx);
        const overlapY = Math.min(ay + ah, by + bh) - Math.max(ay, by);
        if (overlapX > 0 && overlapY > 0) {
          let nx = 0;
          let ny = 0;
          if (overlapX < overlapY) {
            nx = (ax + aw / 2) < (bx + bw / 2) ? -1 : 1;
          } else {
            ny = (ay + ah / 2) < (by + bh / 2) ? -1 : 1;
          }
          return sweepHit(true, 0, nx, ny, ax, ay);
        }

        if (adx === 0 && ady === 0) {
          return sweepHit(false, 1, 0, 0, ax, ay);
        }

        const xTimes = sweepAxisTimes(ax, aw, adx, bx, bw);
        const yTimes = sweepAxisTimes(ay, ah, ady, by, bh);
        const tEnter = Math.max(xTimes.enter, yTimes.enter);
        const tExit = Math.min(xTimes.exit, yTimes.exit);
        if (!(tEnter < tExit) || tEnter > 1 || tEnter < 0) {
          return sweepHit(false, 1, 0, 0, endX, endY);
        }

        let nx = 0;
        let ny = 0;
        if (yTimes.enter > xTimes.enter) {
          ny = ady > 0 ? -1 : 1;
        } else if (xTimes.enter > yTimes.enter) {
          nx = adx > 0 ? -1 : 1;
        } else if (ady !== 0) {
          ny = ady > 0 ? -1 : 1;
        } else {
          nx = adx > 0 ? -1 : 1;
        }

        return sweepHit(true, tEnter, nx, ny, ax + adx * tEnter, ay + ady * tEnter);
      }

      function sweepRects(x, y, w, h, dx, dy, obstacles) {
        const ax = toFiniteNumber(x, 0);
        const ay = toFiniteNumber(y, 0);
        const aw = toFiniteNumber(w, 0);
        const ah = toFiniteNumber(h, 0);
        const adx = toFiniteNumber(dx, 0);
        const ady = toFiniteNumber(dy, 0);
        const endX = ax + adx;
        const endY = ay + ady;
        if (!Array.isArray(obstacles)) {
          return sweepHit(false, 1, 0, 0, endX, endY);
        }

        let best = null;
        for (let i = 0; i < obstacles.length; i++) {
          const obstacle = obstacles[i];
          if (!obstacle || typeof obstacle !== "object" || Array.isArray(obstacle)) {
            continue;
          }
          const ow = toFiniteNumber(obstacle.w, 0);
          const oh = toFiniteNumber(obstacle.h, 0);
          if (ow <= 0 || oh <= 0) {
            continue;
          }
          const next = sweepRect(ax, ay, aw, ah, adx, ady, obstacle.x, obstacle.y, ow, oh);
          if (!next.hit) {
            continue;
          }
          if (!best || next.t < best.t) {
            best = next;
          }
        }

        return best || sweepHit(false, 1, 0, 0, endX, endY);
      }

      function resolveTileGrid(cells, options) {
        const empty = optionHas(options, "empty") ? toFiniteNumber(options.empty, 0) : 0;
        const out = optionHas(options, "out") ? toFiniteNumber(options.out, empty) : empty;
        if (!Array.isArray(cells)) {
          return { nested: false, cells: [], columns: 0, rows: 0, empty: empty, out: out };
        }

        const nested = cells.length > 0 && Array.isArray(cells[0]);
        if (nested) {
          let rows = optionHas(options, "rows")
            ? Math.max(0, Math.floor(toFiniteNumber(options.rows, cells.length)))
            : cells.length;
          if (rows > cells.length) {
            rows = cells.length;
          }
          let columns = optionHas(options, "columns")
            ? Math.max(0, Math.floor(toFiniteNumber(options.columns, 0)))
            : 0;
          if (columns <= 0) {
            let widest = 0;
            for (let i = 0; i < rows; i++) {
              const line = cells[i];
              if (Array.isArray(line) && line.length > widest) {
                widest = line.length;
              }
            }
            columns = widest;
          }
          return { nested: true, cells: cells, columns: columns, rows: rows, empty: empty, out: out };
        }

        const columns = optionHas(options, "columns")
          ? Math.max(0, Math.floor(toFiniteNumber(options.columns, 0)))
          : 0;
        if (columns <= 0) {
          return { nested: false, cells: cells, columns: 0, rows: 0, empty: empty, out: out };
        }
        const rows = optionHas(options, "rows")
          ? Math.max(0, Math.floor(toFiniteNumber(options.rows, 0)))
          : Math.floor(cells.length / columns);
        return { nested: false, cells: cells, columns: columns, rows: rows, empty: empty, out: out };
      }

      function tileGridId(grid, col, row) {
        if (col < 0 || row < 0 || col >= grid.columns || row >= grid.rows) {
          return grid.out;
        }
        if (grid.nested) {
          const line = grid.cells[row];
          if (!Array.isArray(line) || col >= line.length) {
            return grid.out;
          }
          return toFiniteNumber(line[col], grid.out);
        }
        const index = (row * grid.columns) + col;
        if (index < 0 || index >= grid.cells.length) {
          return grid.out;
        }
        return toFiniteNumber(grid.cells[index], grid.out);
      }

      function resolveSolidSet(options) {
        if (!optionHas(options, "solids") || !Array.isArray(options.solids)) {
          return null;
        }
        const solidSet = new Set();
        for (let i = 0; i < options.solids.length; i++) {
          solidSet.add(toFiniteNumber(options.solids[i], 0));
        }
        return solidSet;
      }

      function tileIdIsSolid(id, grid, solidSet) {
        if (solidSet) {
          return solidSet.has(id);
        }
        return id !== grid.empty;
      }

      function tileAt(cells, col, row, options) {
        const opts = options && typeof options === "object" ? options : {};
        const grid = resolveTileGrid(cells, opts);
        const cellX = Math.floor(toFiniteNumber(col, 0));
        const cellY = Math.floor(toFiniteNumber(row, 0));
        return tileGridId(grid, cellX, cellY);
      }

      function drawTiles(handle, cells, tileW, tileH, options) {
        const context = ensureCanvasContext("drawTiles");
        const record = resolveImageHandle(handle);
        if (!record || !record.ready || !record.image) {
          return null;
        }

        const cellW = toFiniteNumber(tileW, 0);
        const cellH = toFiniteNumber(tileH, 0);
        if (cellW <= 0 || cellH <= 0) {
          return null;
        }

        const opts = options && typeof options === "object" ? options : {};
        const grid = resolveTileGrid(cells, opts);
        if (grid.columns <= 0 || grid.rows <= 0) {
          return null;
        }

        const originX = optionNumber(opts, "x", 0);
        const originY = optionNumber(opts, "y", 0);
        const sourceWidth = Math.max(0, optionNumber(opts, "srcW", cellW));
        const sourceHeight = Math.max(0, optionNumber(opts, "srcH", cellH));
        if (sourceWidth <= 0 || sourceHeight <= 0) {
          return null;
        }

        const firstId = optionHas(opts, "firstId") ? toFiniteNumber(opts.firstId, 1) : 1;
        const atlasColumns = optionHas(opts, "atlasColumns")
          ? Math.max(1, Math.floor(toFiniteNumber(opts.atlasColumns, 1)))
          : Math.max(1, Math.floor(record.width / sourceWidth));

        let colStart = 0;
        let colEnd = grid.columns - 1;
        let rowStart = 0;
        let rowEnd = grid.rows - 1;
        const canvasW = state.canvas ? state.canvas.width : 0;
        const canvasH = state.canvas ? state.canvas.height : 0;
        if (canvasW > 0 && canvasH > 0) {
          const zoom = currentZoom();
          const viewLeft = state.cameraX;
          const viewTop = state.cameraY;
          const viewRight = viewLeft + (canvasW / zoom);
          const viewBottom = viewTop + (canvasH / zoom);
          colStart = Math.floor((viewLeft - originX) / cellW) - 1;
          colEnd = Math.floor((viewRight - originX) / cellW) + 1;
          rowStart = Math.floor((viewTop - originY) / cellH) - 1;
          rowEnd = Math.floor((viewBottom - originY) / cellH) + 1;
          if (colStart < 0) colStart = 0;
          if (rowStart < 0) rowStart = 0;
          if (colEnd >= grid.columns) colEnd = grid.columns - 1;
          if (rowEnd >= grid.rows) rowEnd = grid.rows - 1;
        }
        if (colStart > colEnd || rowStart > rowEnd) {
          return null;
        }

        applyDrawStyle(context);
        for (let row = rowStart; row <= rowEnd; row++) {
          for (let col = colStart; col <= colEnd; col++) {
            const id = tileGridId(grid, col, row);
            if (id === grid.empty) {
              continue;
            }
            const atlasIndex = id - firstId;
            if (!(atlasIndex >= 0) || !Number.isFinite(atlasIndex)) {
              continue;
            }
            const index = Math.floor(atlasIndex);
            const sx = (index % atlasColumns) * sourceWidth;
            const sy = Math.floor(index / atlasColumns) * sourceHeight;
            try {
              context.drawImage(
                record.image,
                sx,
                sy,
                sourceWidth,
                sourceHeight,
                worldX(originX + (col * cellW)),
                worldY(originY + (row * cellH)),
                worldSize(cellW, 0),
                worldSize(cellH, 0)
              );
            } catch (_error) {
              // Decode races and detached bitmaps are ignored on the hot path.
            }
          }
        }
        return null;
      }

      function sweepTiles(x, y, w, h, dx, dy, cells, tileW, tileH, options) {
        const ax = toFiniteNumber(x, 0);
        const ay = toFiniteNumber(y, 0);
        const aw = toFiniteNumber(w, 0);
        const ah = toFiniteNumber(h, 0);
        const adx = toFiniteNumber(dx, 0);
        const ady = toFiniteNumber(dy, 0);
        const cellW = toFiniteNumber(tileW, 0);
        const cellH = toFiniteNumber(tileH, 0);
        const endX = ax + adx;
        const endY = ay + ady;
        if (aw <= 0 || ah <= 0 || cellW <= 0 || cellH <= 0) {
          return sweepHit(false, 1, 0, 0, endX, endY);
        }

        const opts = options && typeof options === "object" ? options : {};
        const grid = resolveTileGrid(cells, opts);
        const originX = optionNumber(opts, "x", 0);
        const originY = optionNumber(opts, "y", 0);
        const solidSet = resolveSolidSet(opts);

        const minX = Math.min(ax, endX);
        const minY = Math.min(ay, endY);
        const maxX = Math.max(ax + aw, endX + aw);
        const maxY = Math.max(ay + ah, endY + ah);
        let col0 = Math.floor((minX - originX) / cellW) - 1;
        let col1 = Math.floor((maxX - originX) / cellW) + 1;
        let row0 = Math.floor((minY - originY) / cellH) - 1;
        let row1 = Math.floor((maxY - originY) / cellH) + 1;

        const maxSpan = 1024;
        if (col1 - col0 > maxSpan) {
          col1 = col0 + maxSpan;
        }
        if (row1 - row0 > maxSpan) {
          row1 = row0 + maxSpan;
        }

        let best = null;
        for (let row = row0; row <= row1; row++) {
          for (let col = col0; col <= col1; col++) {
            const id = tileGridId(grid, col, row);
            if (!tileIdIsSolid(id, grid, solidSet)) {
              continue;
            }
            const next = sweepRect(
              ax,
              ay,
              aw,
              ah,
              adx,
              ady,
              originX + (col * cellW),
              originY + (row * cellH),
              cellW,
              cellH
            );
            if (!next.hit) {
              continue;
            }
            if (!best || next.t < best.t) {
              best = next;
            }
          }
        }

        return best || sweepHit(false, 1, 0, 0, endX, endY);
      }

      function isKeyDown(key) {
        return state.keysDown.has(normalizeKey(key));
      }

      function wasKeyPressed(key) {
        return state.keysPressed.has(normalizeKey(key));
      }

      function wasKeyReleased(key) {
        return state.keysReleased.has(normalizeKey(key));
      }

      function getMouseX() {
        return state.mouseX;
      }

      function getMouseY() {
        return state.mouseY;
      }

      function isMouseDown(button) {
        const mouseButton = button === null || button === undefined ? 0 : coerceToInt(button);
        return state.mouseButtonsDown.has(mouseButton);
      }

      function wasMousePressed(button) {
        const mouseButton = button === null || button === undefined ? 0 : coerceToInt(button);
        return state.mouseButtonsPressed.has(mouseButton);
      }

      function wasMouseReleased(button) {
        const mouseButton = button === null || button === undefined ? 0 : coerceToInt(button);
        return state.mouseButtonsReleased.has(mouseButton);
      }

      function getMouseWorldX() {
        return state.mouseX / currentZoom() + state.cameraX;
      }

      function getMouseWorldY() {
        return state.mouseY / currentZoom() + state.cameraY;
      }

      function getTouches() {
        const result = [];
        state.touches.forEach(function (touch) {
          result.push({ id: touch.id, x: touch.x, y: touch.y });
        });
        return result;
      }

      function isGamepadConnected(index) {
        return state.gamepad.isConnected(index);
      }

      function getGamepadAxis(index, axis, deadzone) {
        return state.gamepad.getAxis(index, axis, deadzone);
      }

      function isGamepadButtonDown(index, button) {
        return state.gamepad.isButtonDown(index, button);
      }

      function wasGamepadButtonPressed(index, button) {
        return state.gamepad.wasButtonPressed(index, button);
      }

      function wasGamepadButtonReleased(index, button) {
        return state.gamepad.wasButtonReleased(index, button);
      }

      function audioInit() {
        const context = ensureAudioContext();
        if (!context) return null;
        if (context.state === "suspended" && typeof context.resume === "function") {
          context.resume().catch(() => null);
        }
        return null;
      }

      function audioIsReady() {
        return !!(state.audioContext && state.audioContext.state !== "closed");
      }

      function audioSetMasterVolume(volume) {
        const context = ensureAudioContext();
        if (!context || !state.audioMasterGain) return null;
        const safeVolume = clampFiniteNumber(volume, 0, 1, 0.8);
        state.audioMasterGain.gain.setValueAtTime(safeVolume, context.currentTime);
        return null;
      }

      function audioPlayTone(freqHz, durationMs, waveType, volume) {
        const context = ensureAudioContext();
        if (!context) return null;
        if (context.state === "suspended" && typeof context.resume === "function") {
          context.resume().catch(() => null);
        }
        scheduleToneAt(context.currentTime, freqHz, durationMs, waveType, volume);
        return null;
      }

      function audioPlayNoise(durationMs, volume) {
        const context = ensureAudioContext();
        if (!context || !state.audioMasterGain) return null;
        if (context.state === "suspended" && typeof context.resume === "function") {
          context.resume().catch(() => null);
        }

        const safeDurationMs = clampFiniteNumber(durationMs, 1, 10000, 120);
        const durationSec = safeDurationMs / 1000;
        const safeVolume = clampFiniteNumber(volume, 0, 1, 0.2);
        const noise = context.createBufferSource();
        noise.buffer = getNoiseBuffer(context);
        const gain = context.createGain();
        noise.connect(gain);
        gain.connect(state.audioMasterGain);
        const now = context.currentTime;
        const stopAt = scheduleEnvelope(gain, now, durationSec, safeVolume);
        registerAudioSource(noise, [gain, noise]);
        noise.start(now);
        noise.stop(stopAt);
        return null;
      }

      const VOICE_WAVES = { sine: true, square: true, triangle: true, sawtooth: true, noise: true };

      // A voice is a sound that keeps playing until audioStopVoice: an
      // oscillator (or looping noise) through a low-pass filter and a gain,
      // then a stereo or 3D panner. audioSetVoice glides its pitch, volume,
      // cutoff, pan, and position, so a per-frame engine or wind sound does
      // not click. Voices do not count toward the one-shot source cap.
      function audioCreateVoice(options) {
        const context = ensureAudioContext();
        if (!context || !state.audioMasterGain) return null;
        if (context.state === "suspended" && typeof context.resume === "function") {
          context.resume().catch(() => null);
        }
        const opts = options && typeof options === "object" && !Array.isArray(options) ? options : {};
        const requestedWave = coerceToString(opts.wave || "sawtooth");
        const wave = VOICE_WAVES[requestedWave] ? requestedWave : "sawtooth";
        const now = context.currentTime;

        let source;
        if (wave === "noise") {
          source = context.createBufferSource();
          source.buffer = getNoiseBuffer(context);
          source.loop = true;
        } else {
          source = context.createOscillator();
          source.type = wave;
          source.frequency.setValueAtTime(clampFiniteNumber(opts.freq, 20, 20000, 110), now);
        }
        const filter = context.createBiquadFilter();
        filter.type = "lowpass";
        filter.frequency.setValueAtTime(clampFiniteNumber(opts.cutoff, 20, 20000, 20000), now);
        const gain = context.createGain();
        gain.gain.setValueAtTime(0, now);
        source.connect(filter);
        filter.connect(gain);

        const spatial = resolveSpatial(opts);
        const panner = createSpatialPanner(context, spatial);
        let stereo = null;
        if (panner) {
          gain.connect(panner);
          panner.connect(state.audioMasterGain);
        } else if (typeof context.createStereoPanner === "function") {
          stereo = context.createStereoPanner();
          stereo.pan.setValueAtTime(clampFiniteNumber(opts.pan, -1, 1, 0), now);
          gain.connect(stereo);
          stereo.connect(state.audioMasterGain);
        } else {
          gain.connect(state.audioMasterGain);
        }

        const voice = {
          __maldaAudioVoice: true,
          wave,
          source,
          filter,
          gain,
          panner,
          stereo,
          glide: clampFiniteNumber(opts.glide, 0, 2, 0.03),
          stopped: false
        };
        // Fade in from silence so the first sample does not click.
        setAudioParam(gain.gain, clampFiniteNumber(opts.volume, 0, 1, 0), context, 0.02);
        source.start(now);
        state.audioVoices.push(voice);
        return voice;
      }

      function liveVoice(voice) {
        return !!(voice && voice.__maldaAudioVoice && !voice.stopped && state.audioContext);
      }

      function audioSetVoice(voice, options) {
        if (!liveVoice(voice)) return null;
        const context = state.audioContext;
        const opts = options && typeof options === "object" && !Array.isArray(options) ? options : {};
        const glide = opts.glide === undefined || opts.glide === null
          ? voice.glide
          : clampFiniteNumber(opts.glide, 0, 2, voice.glide);
        if (opts.freq !== undefined && opts.freq !== null && voice.source.frequency) {
          setAudioParam(voice.source.frequency, clampFiniteNumber(opts.freq, 20, 20000, 110), context, glide);
        }
        if (opts.volume !== undefined && opts.volume !== null) {
          setAudioParam(voice.gain.gain, clampFiniteNumber(opts.volume, 0, 1, 0), context, glide);
        }
        if (opts.cutoff !== undefined && opts.cutoff !== null) {
          setAudioParam(voice.filter.frequency, clampFiniteNumber(opts.cutoff, 20, 20000, 20000), context, glide);
        }
        if (opts.pan !== undefined && opts.pan !== null && voice.stereo) {
          setAudioParam(voice.stereo.pan, clampFiniteNumber(opts.pan, -1, 1, 0), context, glide);
        }
        if (Array.isArray(opts.position) && voice.panner) {
          setPannerPosition(voice.panner, audioVector(opts.position, [0, 0, 0]), context, glide);
        }
        return null;
      }

      function audioStopVoice(voice) {
        if (!liveVoice(voice)) return null;
        const context = state.audioContext;
        voice.stopped = true;
        const index = state.audioVoices.indexOf(voice);
        if (index >= 0) state.audioVoices.splice(index, 1);
        setAudioParam(voice.gain.gain, 0, context, 0.03);
        const nodes = [voice.source, voice.filter, voice.gain, voice.panner, voice.stereo];
        voice.source.onended = () => {
          nodes.forEach((node) => {
            if (node && typeof node.disconnect === "function") {
              try {
                node.disconnect();
              } catch (error) {
                // Ignore disconnect races during cleanup.
              }
            }
          });
        };
        try {
          voice.source.stop(context.currentTime + 0.2);
        } catch (error) {
          // Ignore stop errors from already-finished nodes.
        }
        return null;
      }

      // Where the player hears from: usually the camera. forward and up are
      // directions (default looking down -Z with +Y up), as for a three.js camera.
      function audioSetListener(position, forward, up) {
        const context = ensureAudioContext();
        if (!context || !context.listener) return null;
        const listener = context.listener;
        const p = audioVector(position, [0, 0, 0]);
        const f = audioVector(forward, [0, 0, -1]);
        const u = audioVector(up, [0, 1, 0]);
        if (listener.positionX) {
          setAudioParam(listener.positionX, p[0], context, 0.02);
          setAudioParam(listener.positionY, p[1], context, 0.02);
          setAudioParam(listener.positionZ, p[2], context, 0.02);
          setAudioParam(listener.forwardX, f[0], context, 0.02);
          setAudioParam(listener.forwardY, f[1], context, 0.02);
          setAudioParam(listener.forwardZ, f[2], context, 0.02);
          setAudioParam(listener.upX, u[0], context, 0.02);
          setAudioParam(listener.upY, u[1], context, 0.02);
          setAudioParam(listener.upZ, u[2], context, 0.02);
        } else {
          if (typeof listener.setPosition === "function") listener.setPosition(p[0], p[1], p[2]);
          if (typeof listener.setOrientation === "function") listener.setOrientation(f[0], f[1], f[2], u[0], u[1], u[2]);
        }
        return null;
      }

      function audioPlaySample(url, volume, options) {
        const safeUrl = coerceToString(url || "");
        if (!safeUrl) return null;

        const context = ensureAudioContext();
        if (!context || !state.audioMasterGain) return null;
        if (context.state === "suspended" && typeof context.resume === "function") {
          context.resume().catch(() => null);
        }

        const playArgs = resolveSamplePlayArgs(volume, options);
        let entry = state.audioSampleCache.get(safeUrl);
        if (entry && entry.status === "error") {
          state.audioSampleCache.delete(safeUrl);
          entry = null;
        }

        if (entry && entry.status === "ready") {
          startSamplePlayback(
            context,
            entry.buffer,
            safeUrl,
            playArgs.volume,
            playArgs.loop,
            playArgs.pan,
            playArgs.playbackRate,
            playArgs.spatial
          );
          return null;
        }

        if (entry && entry.status === "loading") {
          enqueueSamplePlay(safeUrl, playArgs.volume, playArgs.loop, playArgs.pan, playArgs.playbackRate, playArgs.spatial);
          return null;
        }

        state.audioSampleCache.set(safeUrl, {
          status: "loading",
          buffer: null,
          pending: [{
            volume: playArgs.volume,
            loop: playArgs.loop,
            pan: playArgs.pan,
            playbackRate: playArgs.playbackRate,
            spatial: playArgs.spatial
          }]
        });
        beginSampleDecode(context, safeUrl);
        return null;
      }

      function audioStopSample(url) {
        const hasUrl = !(url === undefined || url === null || coerceToString(url) === "");
        const safeUrl = hasUrl ? coerceToString(url) : "";

        if (!hasUrl) {
          for (const entry of state.audioSampleCache.values()) {
            if (entry && Array.isArray(entry.pending)) {
              entry.pending.length = 0;
            }
          }
        } else {
          const entry = state.audioSampleCache.get(safeUrl);
          if (entry && Array.isArray(entry.pending)) {
            entry.pending.length = 0;
          }
        }

        const currentSources = state.audioActiveSources.slice();
        for (let i = 0; i < currentSources.length; i++) {
          const record = currentSources[i];
          if (!record || record.kind !== "sample") continue;
          if (hasUrl && record.url !== safeUrl) continue;
          if (record.source && typeof record.source.stop === "function") {
            try {
              record.source.stop();
            } catch (error) {
              // Ignore stop errors from already-finished nodes.
            }
          }
        }

        return null;
      }

      function audioStopPattern() {
        if (state.audioPatternTimer !== null) {
          clearInterval(state.audioPatternTimer);
          state.audioPatternTimer = null;
        }
        state.audioPatternState = null;
        return null;
      }

      function audioStopAll() {
        audioStopPattern();
        audioStopTrack();
        state.audioVoices.slice().forEach(audioStopVoice);
        const currentSources = state.audioActiveSources.slice();
        for (let i = 0; i < currentSources.length; i++) {
          const source = currentSources[i].source;
          if (source && typeof source.stop === "function") {
            try {
              source.stop();
            } catch (error) {
              // Ignore stop errors from already-finished nodes.
            }
          }
        }
        state.audioActiveSources.length = 0;
        return null;
      }

      function clearMusicTrackElement() {
        if (!state.musicTrackAudio) return;
        try {
          state.musicTrackAudio.pause();
        } catch (error) {
          // Ignore pause errors.
        }
        state.musicTrackAudio.src = "";
        state.musicTrackAudio.load();
        state.musicTrackAudio = null;
        state.musicTrackReady = false;
        state.musicTrackPlaying = false;
      }

      function audioLoadTrack(source, options) {
        requireBrowserApi("mlRuntime.game.audioLoadTrack");
        const safeSource = coerceToString(source || "");
        const safeOptions = options && typeof options === "object" ? options : {};
        if (!safeSource) {
          state.musicTrackError = "Track source is required.";
          return null;
        }

        clearMusicTrackElement();
        state.musicTrackSource = safeSource;
        state.musicTrackError = null;

        try {
          const track = new Audio(safeSource);
          track.preload = "auto";
          state.musicTrackLoop = safeOptions.loop === undefined ? true : !!safeOptions.loop;
          state.musicTrackVolume = clampFiniteNumber(safeOptions.volume, 0, 1, state.musicTrackVolume);
          track.loop = state.musicTrackLoop;
          track.volume = state.musicTrackVolume;

          track.addEventListener("canplay", () => {
            state.musicTrackReady = true;
          });
          track.addEventListener("playing", () => {
            state.musicTrackPlaying = true;
          });
          track.addEventListener("pause", () => {
            state.musicTrackPlaying = false;
          });
          track.addEventListener("ended", () => {
            state.musicTrackPlaying = false;
          });
          track.addEventListener("error", () => {
            state.musicTrackError = "Failed to load music track.";
            state.musicTrackReady = false;
            state.musicTrackPlaying = false;
          });

          state.musicTrackAudio = track;
          if (safeOptions.autoplay) {
            audioPlayTrack();
          }
        } catch (error) {
          state.musicTrackError = error && typeof error.message === "string"
            ? error.message
            : "Failed to initialize music track.";
          return null;
        }
        return null;
      }

      function audioPlayTrack() {
        if (!state.musicTrackAudio) {
          state.musicTrackError = "No music track loaded.";
          return null;
        }
        state.musicTrackAudio.loop = state.musicTrackLoop;
        state.musicTrackAudio.volume = state.musicTrackVolume;
        const playPromise = state.musicTrackAudio.play();
        if (playPromise && typeof playPromise.then === "function") {
          playPromise
            .then(() => {
              state.musicTrackError = null;
              state.musicTrackPlaying = true;
            })
            .catch((error) => {
              state.musicTrackError = error && typeof error.message === "string"
                ? error.message
                : "Failed to play music track.";
            });
        }
        return null;
      }

      function audioStopTrack() {
        if (!state.musicTrackAudio) return null;
        try {
          state.musicTrackAudio.pause();
          state.musicTrackAudio.currentTime = 0;
          state.musicTrackPlaying = false;
        } catch (error) {
          state.musicTrackError = error && typeof error.message === "string"
            ? error.message
            : "Failed to stop music track.";
        }
        return null;
      }

      function audioSetTrackOptions(options) {
        const safeOptions = options && typeof options === "object" ? options : {};
        if (safeOptions.volume !== undefined) {
          state.musicTrackVolume = clampFiniteNumber(safeOptions.volume, 0, 1, state.musicTrackVolume);
        }
        if (safeOptions.loop !== undefined) {
          state.musicTrackLoop = !!safeOptions.loop;
        }
        if (state.musicTrackAudio) {
          state.musicTrackAudio.volume = state.musicTrackVolume;
          state.musicTrackAudio.loop = state.musicTrackLoop;
        }
        return null;
      }

      function audioTrackIsReady() {
        if (!state.musicTrackAudio) return false;
        return state.musicTrackReady || state.musicTrackAudio.readyState >= 2;
      }

      function audioGetTrackInfo() {
        return {
          ready: audioTrackIsReady(),
          source: state.musicTrackSource,
          playing: !!state.musicTrackPlaying,
          loop: !!state.musicTrackLoop,
          volume: state.musicTrackVolume,
          backendError: state.musicTrackError
        };
      }

      function normalizePatternEvents(pattern) {
        if (!pattern || typeof pattern !== "object") return null;
        const tracks = Array.isArray(pattern.tracks) ? pattern.tracks : [];
        const tempoBpm = clampFiniteNumber(pattern.tempoBpm, 30, 300, 120);
        const loop = !!pattern.loop;
        const events = [];
        let maxBeat = 0;

        for (let trackIndex = 0; trackIndex < tracks.length; trackIndex++) {
          const track = tracks[trackIndex];
          if (!Array.isArray(track)) continue;
          for (let eventIndex = 0; eventIndex < track.length; eventIndex++) {
            const event = track[eventIndex];
            if (!event || typeof event !== "object") continue;
            const atBeats = clampFiniteNumber(event.atBeats, 0, 100000, 0);
            const durBeats = clampFiniteNumber(event.durBeats, 0.01, 64, 0.25);
            const noteHz = clampFiniteNumber(event.noteHz, 20, 20000, 440);
            const waveType = coerceToString(event.waveType || "square");
            const volume = clampFiniteNumber(event.volume, 0, 1, 0.25);
            maxBeat = Math.max(maxBeat, atBeats + durBeats);
            events.push({ atBeats, durBeats, noteHz, waveType, volume });
          }
        }

        events.sort((a, b) => a.atBeats - b.atBeats);
        return {
          tempoBpm,
          loop,
          events,
          loopBeats: Math.max(maxBeat, 0.25)
        };
      }

      function audioPlayPattern(pattern) {
        const context = ensureAudioContext();
        if (!context) return null;
        if (context.state === "suspended" && typeof context.resume === "function") {
          context.resume().catch(() => null);
        }

        const normalized = normalizePatternEvents(pattern);
        if (!normalized || normalized.events.length === 0) {
          return null;
        }

        audioStopPattern();

        state.audioPatternState = {
          normalized,
          startTime: context.currentTime + 0.02,
          cycleStartTime: context.currentTime + 0.02,
          nextEventIndex: 0
        };

        const scheduleAheadSec = 0.12;
        const tickMs = 25;
        state.audioPatternTimer = setInterval(() => {
          if (!state.audioPatternState || !state.audioContext || state.audioContext.state === "closed") {
            audioStopPattern();
            return;
          }

          const patternState = state.audioPatternState;
          const patternData = patternState.normalized;
          const beatToSec = 60 / patternData.tempoBpm;
          const loopSec = patternData.loopBeats * beatToSec;
          const horizon = state.audioContext.currentTime + scheduleAheadSec;

          while (patternState.cycleStartTime <= horizon) {
            if (patternState.nextEventIndex >= patternData.events.length) {
              if (patternData.loop) {
                patternState.nextEventIndex = 0;
                patternState.cycleStartTime += loopSec;
                continue;
              }
              audioStopPattern();
              return;
            }

            const event = patternData.events[patternState.nextEventIndex];
            const eventStart = patternState.cycleStartTime + (event.atBeats * beatToSec);
            if (eventStart > horizon) {
              break;
            }

            scheduleToneAt(
              eventStart,
              event.noteHz,
              event.durBeats * beatToSec * 1000,
              event.waveType,
              event.volume
            );
            patternState.nextEventIndex += 1;
          }
        }, tickMs);

        return null;
      }

      function beginLoop(apiName, updateFn, renderFn) {
        ensureCanvasContext(apiName);
        requireBrowserApi("mlRuntime.game." + apiName);
        if (typeof window.requestAnimationFrame !== "function") {
          throw new Error("mlRuntime.game." + apiName + " requires window.requestAnimationFrame.");
        }
        if (state.running) {
          throw new Error("mlRuntime.game." + apiName + " cannot be called while a game loop is already running.");
        }
        if (typeof updateFn !== "function") {
          throw new Error("mlRuntime.game." + apiName + " requires updateFn(dtMs) to be a function.");
        }
        if (renderFn !== null && renderFn !== undefined && typeof renderFn !== "function") {
          throw new Error("mlRuntime.game." + apiName + " expected renderFn to be a function when provided.");
        }
      }

      function haltLoop() {
        state.running = false;
        state.rafId = null;
        state.lastTimestamp = null;
        state.fixedAccumulator = 0;
      }

      function start(updateFn, renderFn) {
        beginLoop("start", updateFn, renderFn);

        state.running = true;
        state.lastTimestamp = null;
        state.fixedAccumulator = 0;

        const frame = (timestamp) => {
          if (!state.running) return;

          try {
            const currentTimestamp = toFiniteNumber(timestamp, 0);
            const dtMs = state.lastTimestamp === null ? 0 : Math.max(0, currentTimestamp - state.lastTimestamp);
            state.lastTimestamp = currentTimestamp;

            beginInputFrame();
            updateFn(dtMs);
            endInputFrame();
            if (typeof renderFn === "function") {
              renderFn();
            }
          } catch (error) {
            endInputFrame();
            haltLoop();
            throw error;
          }

          if (state.running) {
            state.rafId = window.requestAnimationFrame(frame);
          }
        };

        state.rafId = window.requestAnimationFrame(frame);
        return null;
      }

      function startFixed(updateFn, renderFn, tickMs) {
        if (typeof renderFn === "number" && (tickMs === undefined || tickMs === null)) {
          tickMs = renderFn;
          renderFn = undefined;
        }

        beginLoop("startFixed", updateFn, renderFn);

        const resolvedTick = tickMs === undefined || tickMs === null
          ? 1000 / 60
          : clampFiniteNumber(tickMs, 1, 1000, 1000 / 60);

        state.running = true;
        state.lastTimestamp = null;
        state.fixedAccumulator = 0;
        state.fixedTickMs = resolvedTick;

        const maxUpdates = 5;
        const frame = (timestamp) => {
          if (!state.running) return;

          try {
            const currentTimestamp = toFiniteNumber(timestamp, 0);
            const dtMs = state.lastTimestamp === null ? 0 : Math.max(0, currentTimestamp - state.lastTimestamp);
            state.lastTimestamp = currentTimestamp;
            state.fixedAccumulator += dtMs;

            let steps = 0;
            while (state.fixedAccumulator >= state.fixedTickMs && steps < maxUpdates) {
              state.fixedAccumulator -= state.fixedTickMs;
              steps += 1;
              beginInputFrame();
              try {
                updateFn(state.fixedTickMs);
              } finally {
                endInputFrame();
              }
            }
            if (steps >= maxUpdates) {
              state.fixedAccumulator = 0;
            }

            if (typeof renderFn === "function") {
              renderFn();
            }
          } catch (error) {
            endInputFrame();
            haltLoop();
            throw error;
          }

          if (state.running) {
            state.rafId = window.requestAnimationFrame(frame);
          }
        };

        state.rafId = window.requestAnimationFrame(frame);
        return null;
      }

      function stop() {
        requireBrowserApi("mlRuntime.game.stop");
        if (!state.running) {
          throw new Error("mlRuntime.game.stop cannot be called when the game loop is not running.");
        }

        state.running = false;
        if (state.rafId !== null && typeof window.cancelAnimationFrame === "function") {
          window.cancelAnimationFrame(state.rafId);
        }
        haltLoop();
        resetKeyboardAndPointerState();
        return null;
      }

      const GAME_SAVE_PREFIX = "malda.game.";

      function getLocalStorage() {
        try {
          if (typeof window === "undefined" || !window.localStorage) return null;
          return window.localStorage;
        } catch (error) {
          return null;
        }
      }

      function serializeSaveValue(value) {
        try {
          const json = toJSON(value);
          if (typeof json === "string") return json;
        } catch (error) {
          // Fall through to string coercion.
        }
        try {
          return JSON.stringify(coerceToString(value));
        } catch (error) {
          return null;
        }
      }

      function save(key, value) {
        const name = coerceToString(key || "");
        if (!name) return null;
        const storage = getLocalStorage();
        if (!storage || typeof storage.setItem !== "function") return null;
        const json = serializeSaveValue(value);
        if (typeof json !== "string") return null;
        try {
          storage.setItem(GAME_SAVE_PREFIX + name, json);
        } catch (error) {
          // QuotaExceeded or private-mode: no-op.
        }
        return null;
      }

      function load(key) {
        const name = coerceToString(key || "");
        if (!name) return null;
        const storage = getLocalStorage();
        if (!storage || typeof storage.getItem !== "function") return null;
        try {
          const raw = storage.getItem(GAME_SAVE_PREFIX + name);
          if (raw === null || raw === undefined) return null;
          return parseJSON(raw);
        } catch (error) {
          return null;
        }
      }

      function removeSave(key) {
        const name = coerceToString(key || "");
        if (!name) return null;
        const storage = getLocalStorage();
        if (!storage || typeof storage.removeItem !== "function") return null;
        try {
          storage.removeItem(GAME_SAVE_PREFIX + name);
        } catch (error) {
          // Missing storage: no-op.
        }
        return null;
      }

      return {
        createCanvas,
        setBackground,
        clear,
        fillRect,
        fillCircle,
        strokeCircle,
        drawText,
        measureText,
        drawLine,
        strokeRect,
        setAlpha,
        setBlend,
        getBlend,
        setPixelated,
        getCanvasWidth,
        getCanvasHeight,
        setCamera,
        followCamera,
        getCameraX,
        getCameraY,
        setCameraZoom,
        getCameraZoom,
        pushCamera,
        popCamera,
        screenToWorld,
        worldToScreen,
        loadImage,
        imageIsReady,
        imageWidth,
        imageHeight,
        drawImage,
        drawImageRect,
        drawImageEx,
        drawTiles,
        createPixelBuffer,
        setPixel,
        blitPixels,
        overlapRect,
        overlapCircle,
        pointInRect,
        pointInCircle,
        sweepRect,
        sweepRects,
        tileAt,
        sweepTiles,
        isKeyDown,
        wasKeyPressed,
        wasKeyReleased,
        getMouseX,
        getMouseY,
        getMouseWorldX,
        getMouseWorldY,
        isMouseDown,
        wasMousePressed,
        wasMouseReleased,
        getTouches,
        isGamepadConnected,
        getGamepadAxis,
        isGamepadButtonDown,
        wasGamepadButtonPressed,
        wasGamepadButtonReleased,
        audioInit,
        audioIsReady,
        audioSetMasterVolume,
        audioPlayTone,
        audioPlayNoise,
        audioCreateVoice,
        audioSetVoice,
        audioStopVoice,
        audioSetListener,
        audioPlaySample,
        audioStopSample,
        audioStopAll,
        audioLoadTrack,
        audioPlayTrack,
        audioStopTrack,
        audioSetTrackOptions,
        audioTrackIsReady,
        audioGetTrackInfo,
        audioPlayPattern,
        audioStopPattern,
        start,
        startFixed,
        stop,
        save,
        load,
        removeSave
      };
    })(),
    // @malda-runtime-area-end game
    // @malda-runtime-area three
    three: (() => {
      const state = {
        renderer: null,
        domElement: null,
        running: false,
        rafId: null,
        lastTimestamp: null,
        fixedAccumulator: 0,
        fixedTickMs: 1000 / 60,
        fixedAlpha: 0,
        clearColor: "#000000",
        keysDown: new Set(),
        pendingKeyPressed: new Set(),
        pendingKeyReleased: new Set(),
        keysPressed: new Set(),
        keysReleased: new Set(),
        mouseButtonsDown: new Set(),
        pendingMousePressed: new Set(),
        pendingMouseReleased: new Set(),
        mouseButtonsPressed: new Set(),
        mouseButtonsReleased: new Set(),
        gamepad: createGamepadInput(),
        mouseX: 0,
        mouseY: 0,
        listenersAttached: false,
        listeners: null,
        textureCache: new Map(),
        modelCache: new Map(),
        logicalWidth: 1,
        logicalHeight: 1,
        basePixelRatio: 1,
        renderScale: 1,
        autoScale: null,
        statsWindowStart: null,
        statsFrames: 0,
        statsSkipUntil: 0,
        fps: 0,
        frameMs: 0,
        statsOverlay: null,
        statsVisible: false,
        materialsDirty: false,
        instanceScratch: null,
        colorScratch: null,
        raycaster: null,
        pickTarget: null
      };

      function normalizeKey(key) {
        return coerceToString(key).toLowerCase();
      }

      function clampFiniteNumber(value, minValue, maxValue, fallback) {
        const numeric = toFiniteNumber(value, fallback);
        return Math.min(maxValue, Math.max(minValue, numeric));
      }

      function ensureThree(apiName) {
        requireBrowserApi("mlRuntime.three." + apiName);
        if (!global.THREE) {
          throw new Error("mlRuntime.three." + apiName + " requires globalThis.THREE. Load a compatible three.js browser bundle before malda-js-runtime.js and the compiled MALDA script. The repository includes Examples/Web/wwwroot/vendor/three.min.js.");
        }
        return global.THREE;
      }

      function ensureRenderer(apiName) {
        if (!state.renderer || !state.domElement) {
          throw new Error("mlRuntime.three." + apiName + " requires three.createRenderer(width, height, mountSelector?) to be called first.");
        }
        return state.renderer;
      }

      function resolveMountTarget(mountSelector, apiName) {
        let mount = document.body;
        if (mountSelector !== null && mountSelector !== undefined && coerceToString(mountSelector) !== "") {
          mount = document.querySelector(coerceToString(mountSelector));
          if (!mount) {
            throw new Error("mlRuntime.three." + apiName + " could not find mount target: " + coerceToString(mountSelector));
          }
        }
        return mount;
      }

      function clearRendererElement() {
        if (state.domElement && state.domElement.parentNode) {
          state.domElement.parentNode.removeChild(state.domElement);
        }
        if (state.renderer && typeof state.renderer.dispose === "function") {
          state.renderer.dispose();
        }
        state.renderer = null;
        state.domElement = null;
      }

      function updateMousePosition(event) {
        if (!state.domElement) return;
        const rect = state.domElement.getBoundingClientRect();
        const displayX = toFiniteNumber(event.clientX, 0) - rect.left;
        const displayY = toFiniteNumber(event.clientY, 0) - rect.top;
        const renderWidth = state.logicalWidth;
        const renderHeight = state.logicalHeight;
        const scaleX = rect.width > 0 ? renderWidth / rect.width : 1;
        const scaleY = rect.height > 0 ? renderHeight / rect.height : 1;
        state.mouseX = displayX * scaleX;
        state.mouseY = displayY * scaleY;
      }

      function updateMouseFromTouch(touch) {
        if (!state.domElement || !touch) return;
        const rect = state.domElement.getBoundingClientRect();
        const displayX = toFiniteNumber(touch.clientX, 0) - rect.left;
        const displayY = toFiniteNumber(touch.clientY, 0) - rect.top;
        const renderWidth = state.logicalWidth;
        const renderHeight = state.logicalHeight;
        const scaleX = rect.width > 0 ? renderWidth / rect.width : 1;
        const scaleY = rect.height > 0 ? renderHeight / rect.height : 1;
        state.mouseX = displayX * scaleX;
        state.mouseY = displayY * scaleY;
      }

      function setKeyDown(key, isDown) {
        if (isDown) {
          if (!state.keysDown.has(key)) {
            state.pendingKeyPressed.add(key);
            state.pendingKeyReleased.delete(key);
          }
          state.keysDown.add(key);
        } else {
          if (state.keysDown.has(key)) {
            state.pendingKeyReleased.add(key);
          }
          state.keysDown.delete(key);
        }
      }

      function setMouseButtonDown(button, isDown) {
        const mouseButton = coerceToInt(button);
        if (isDown) {
          if (!state.mouseButtonsDown.has(mouseButton)) {
            state.pendingMousePressed.add(mouseButton);
            state.pendingMouseReleased.delete(mouseButton);
          }
          state.mouseButtonsDown.add(mouseButton);
        } else {
          if (state.mouseButtonsDown.has(mouseButton)) {
            state.pendingMouseReleased.add(mouseButton);
          }
          state.mouseButtonsDown.delete(mouseButton);
        }
      }

      function resetInputState() {
        state.keysDown.clear();
        state.pendingKeyPressed.clear();
        state.pendingKeyReleased.clear();
        state.keysPressed.clear();
        state.keysReleased.clear();
        state.mouseButtonsDown.clear();
        state.pendingMousePressed.clear();
        state.pendingMouseReleased.clear();
        state.mouseButtonsPressed.clear();
        state.mouseButtonsReleased.clear();
        state.gamepad.reset();
      }

      // Same edge contract as game.*: presses and releases seen since the last
      // update are readable for one update, then cleared.
      function beginInputFrame() {
        state.keysPressed = state.pendingKeyPressed;
        state.keysReleased = state.pendingKeyReleased;
        state.pendingKeyPressed = new Set();
        state.pendingKeyReleased = new Set();
        state.mouseButtonsPressed = state.pendingMousePressed;
        state.mouseButtonsReleased = state.pendingMouseReleased;
        state.pendingMousePressed = new Set();
        state.pendingMouseReleased = new Set();
        state.gamepad.beginFrame();
      }

      function endInputFrame() {
        state.keysPressed = new Set();
        state.keysReleased = new Set();
        state.mouseButtonsPressed.clear();
        state.mouseButtonsReleased.clear();
        state.gamepad.endFrame();
      }

      function attachInputListeners() {
        if (state.listenersAttached || !state.domElement) return;

        const onKeyDown = (event) => {
          setKeyDown(normalizeKey(event.key), true);
        };
        const onKeyUp = (event) => {
          setKeyDown(normalizeKey(event.key), false);
        };
        const onWindowBlur = () => {
          resetInputState();
        };
        const onMouseMove = (event) => {
          updateMousePosition(event);
        };
        const onMouseDown = (event) => {
          updateMousePosition(event);
          setMouseButtonDown(event.button, true);
        };
        const onMouseUp = (event) => {
          setMouseButtonDown(event.button, false);
        };
        const onTouchStart = (event) => {
          if (event.cancelable) event.preventDefault();
          const touch = event.touches[0] || event.changedTouches[0];
          if (touch) {
            updateMouseFromTouch(touch);
            setMouseButtonDown(0, true);
          }
        };
        const onTouchMove = (event) => {
          if (event.cancelable) event.preventDefault();
          const touch = event.touches[0];
          if (touch) {
            updateMouseFromTouch(touch);
          }
        };
        const onTouchEnd = () => {
          setMouseButtonDown(0, false);
        };
        const onTouchCancel = () => {
          setMouseButtonDown(0, false);
        };

        window.addEventListener("keydown", onKeyDown);
        window.addEventListener("keyup", onKeyUp);
        window.addEventListener("blur", onWindowBlur);
        window.addEventListener("mousemove", onMouseMove);
        window.addEventListener("mousedown", onMouseDown);
        window.addEventListener("mouseup", onMouseUp);
        window.addEventListener("touchstart", onTouchStart, { passive: false });
        window.addEventListener("touchmove", onTouchMove, { passive: false });
        window.addEventListener("touchend", onTouchEnd, { passive: true });
        window.addEventListener("touchcancel", onTouchCancel, { passive: true });

        state.listeners = {
          onKeyDown,
          onKeyUp,
          onWindowBlur,
          onMouseMove,
          onMouseDown,
          onMouseUp,
          onTouchStart,
          onTouchMove,
          onTouchEnd,
          onTouchCancel
        };
        state.listenersAttached = true;
      }

      function detachInputListeners() {
        if (!state.listenersAttached || !state.listeners) return;

        window.removeEventListener("keydown", state.listeners.onKeyDown);
        window.removeEventListener("keyup", state.listeners.onKeyUp);
        window.removeEventListener("blur", state.listeners.onWindowBlur);
        window.removeEventListener("mousemove", state.listeners.onMouseMove);
        window.removeEventListener("mousedown", state.listeners.onMouseDown);
        window.removeEventListener("mouseup", state.listeners.onMouseUp);
        window.removeEventListener("touchstart", state.listeners.onTouchStart);
        window.removeEventListener("touchmove", state.listeners.onTouchMove);
        window.removeEventListener("touchend", state.listeners.onTouchEnd);
        window.removeEventListener("touchcancel", state.listeners.onTouchCancel);

        state.listeners = null;
        state.listenersAttached = false;
      }

      function createRenderer(width, height, mountSelector) {
        const THREE = ensureThree("createRenderer");
        if (state.running) {
          throw new Error("mlRuntime.three.createRenderer cannot be called while the render loop is running. Call three.stop() first.");
        }

        const renderWidth = Math.max(1, coerceToInt(width));
        const renderHeight = Math.max(1, coerceToInt(height));
        const mount = resolveMountTarget(mountSelector, "createRenderer");
        const renderer = new THREE.WebGLRenderer({ antialias: true });

        renderer.setSize(renderWidth, renderHeight, false);
        renderer.setClearColor(state.clearColor);
        state.basePixelRatio = typeof window.devicePixelRatio === "number" && Number.isFinite(window.devicePixelRatio)
          ? Math.min(window.devicePixelRatio, 2)
          : 1;
        state.renderScale = 1;
        state.autoScale = null;
        if (typeof renderer.setPixelRatio === "function") {
          renderer.setPixelRatio(state.basePixelRatio);
        }

        detachInputListeners();
        clearRendererElement();

        const domElement = renderer.domElement;
        domElement.style.touchAction = "none";
        domElement.style.display = "block";
        domElement.style.width = renderWidth + "px";
        domElement.style.height = renderHeight + "px";

        mount.appendChild(domElement);
        state.renderer = renderer;
        state.domElement = domElement;
        state.logicalWidth = renderWidth;
        state.logicalHeight = renderHeight;
        state.lastTimestamp = null;
        resetInputState();
        state.mouseX = 0;
        state.mouseY = 0;
        attachInputListeners();
        try {
          if (window.location && /malda-stats/.test(coerceToString(window.location.hash))) {
            showStats(true);
          }
        } catch (_error) {
          // No location in a sandboxed host: the overlay stays off.
        }
        return renderer;
      }

      function applyPixelRatio() {
        if (state.renderer && typeof state.renderer.setPixelRatio === "function") {
          state.renderer.setPixelRatio(state.basePixelRatio * state.renderScale);
        }
      }

      // Scale of the drawing buffer against the CSS size (times devicePixelRatio,
      // capped at 2). The canvas keeps its on-page size; the browser stretches it.
      function setRenderScale(renderer, scale) {
        ensureRenderer("setRenderScale");
        state.autoScale = null;
        state.renderScale = clampFiniteNumber(scale, 0.25, 2, 1);
        applyPixelRatio();
        return null;
      }

      // Lowers the render scale when the frame rate falls under 90% of targetFps
      // and raises it in 0.05 steps after 3 s at the target. Each drop holds the
      // scale for 4 s so it does not bounce. targetFps should not exceed the
      // display rate, or the scale only goes down.
      function setAutoRenderScale(renderer, targetFps, minScale, maxScale) {
        ensureRenderer("setAutoRenderScale");
        const low = minScale === undefined || minScale === null ? 0.5 : clampFiniteNumber(minScale, 0.25, 2, 0.5);
        const high = maxScale === undefined || maxScale === null ? 1 : clampFiniteNumber(maxScale, low, 2, 1);
        state.autoScale = {
          targetFps: targetFps === undefined || targetFps === null ? 60 : clampFiniteNumber(targetFps, 10, 240, 60),
          minScale: low,
          maxScale: high,
          goodMs: 0,
          holdUntil: 0
        };
        state.renderScale = Math.min(high, Math.max(low, state.renderScale));
        applyPixelRatio();
        return null;
      }

      function getRenderScale() {
        return state.renderScale;
      }

      function stepAutoScale(now, elapsed) {
        const auto = state.autoScale;
        if (!auto) return;
        let next = state.renderScale;
        if (state.fps < auto.targetFps * 0.9) {
          next = Math.max(auto.minScale, state.renderScale * 0.85);
          auto.goodMs = 0;
          auto.holdUntil = now + 4000;
        } else if (state.fps >= auto.targetFps * 0.97) {
          auto.goodMs += elapsed;
          if (auto.goodMs >= 3000 && now >= auto.holdUntil) {
            next = Math.min(auto.maxScale, state.renderScale + 0.05);
            auto.goodMs = 0;
          }
        } else {
          auto.goodMs = 0;
        }
        if (Math.abs(next - state.renderScale) > 0.001) {
          state.renderScale = next;
          applyPixelRatio();
        }
      }

      function resetFrameStats() {
        state.statsWindowStart = null;
        state.statsFrames = 0;
        state.statsSkipUntil = 0;
      }

      // A hidden tab gets no animation frames; the gap is not a slow frame.
      if (typeof document !== "undefined" && document && typeof document.addEventListener === "function") {
        document.addEventListener("visibilitychange", resetFrameStats);
      }

      // Frame rate over 0.5 s windows (a frame slower than that closes its own
      // window). The first second of a loop (shader compile) and the first
      // second after the tab comes back do not move the auto scale.
      function sampleFrame(timestamp) {
        if (state.statsWindowStart === null) {
          state.statsWindowStart = timestamp;
          state.statsFrames = 0;
          state.statsSkipUntil = timestamp + 1000;
          return;
        }
        state.statsFrames += 1;
        const elapsed = timestamp - state.statsWindowStart;
        if (elapsed < 500) return;
        state.fps = (state.statsFrames * 1000) / elapsed;
        state.frameMs = elapsed / state.statsFrames;
        state.statsWindowStart = timestamp;
        state.statsFrames = 0;
        if (timestamp >= state.statsSkipUntil) {
          stepAutoScale(timestamp, elapsed);
        }
        refreshStatsOverlay();
      }

      function getStats() {
        const info = state.renderer && state.renderer.info && state.renderer.info.render
          ? state.renderer.info.render
          : {};
        return {
          fps: Math.round(state.fps * 10) / 10,
          frameMs: Math.round(state.frameMs * 10) / 10,
          renderScale: Math.round(state.renderScale * 100) / 100,
          autoScale: state.autoScale !== null,
          width: state.domElement ? coerceToInt(state.domElement.width) : 0,
          height: state.domElement ? coerceToInt(state.domElement.height) : 0,
          drawCalls: coerceToInt(info.calls),
          triangles: coerceToInt(info.triangles)
        };
      }

      function refreshStatsOverlay() {
        const overlay = state.statsOverlay;
        if (!overlay || !state.statsVisible || !state.domElement) return;
        const stats = getStats();
        if (typeof state.domElement.getBoundingClientRect === "function") {
          const rect = state.domElement.getBoundingClientRect();
          overlay.style.left = Math.round(rect.left + 6) + "px";
          overlay.style.top = Math.round(rect.top + 6) + "px";
        }
        overlay.textContent = stats.fps.toFixed(1) + " fps  " + stats.frameMs.toFixed(1) + " ms  scale "
          + stats.renderScale.toFixed(2) + (stats.autoScale ? " auto" : "") + "  " + stats.width + "x" + stats.height;
      }

      // Small fixed overlay over the canvas corner: fps, frame time, render
      // scale, and drawing-buffer size, refreshed twice a second. The page hash
      // #malda-stats turns it on without code.
      function showStats(visible) {
        const on = !(visible === false || visible === null);
        state.statsVisible = on;
        if (on && !state.statsOverlay && typeof document !== "undefined" && document.body) {
          const overlay = document.createElement("div");
          const style = overlay.style || {};
          style.position = "fixed";
          style.zIndex = "1000";
          style.pointerEvents = "none";
          style.padding = "3px 6px";
          style.font = "12px ui-monospace, Consolas, monospace";
          style.color = "#d8f3dc";
          style.background = "rgba(0, 0, 0, 0.6)";
          style.borderRadius = "3px";
          style.whiteSpace = "pre";
          document.body.appendChild(overlay);
          state.statsOverlay = overlay;
        }
        if (state.statsOverlay && state.statsOverlay.style) {
          state.statsOverlay.style.display = on ? "block" : "none";
        }
        refreshStatsOverlay();
        return null;
      }

      function setClearColor(renderer, color) {
        const targetRenderer = renderer || ensureRenderer("setClearColor");
        state.clearColor = coerceToString(color || "#000000");
        targetRenderer.setClearColor(state.clearColor);
        return null;
      }

      function createScene() {
        const THREE = ensureThree("createScene");
        return new THREE.Scene();
      }

      function createPerspectiveCamera(fovDeg, aspect, near, far) {
        const THREE = ensureThree("createPerspectiveCamera");
        return new THREE.PerspectiveCamera(
          clampFiniteNumber(fovDeg, 1, 179, 75),
          Math.max(0.0001, toFiniteNumber(aspect, 1)),
          Math.max(0.0001, toFiniteNumber(near, 0.1)),
          Math.max(0.0002, toFiniteNumber(far, 1000))
        );
      }

      function setPosition(object, x, y, z) {
        if (!object || !object.position || typeof object.position.set !== "function") {
          throw new Error("mlRuntime.three.setPosition expects an object with position.set(x, y, z).");
        }
        object.position.set(toFiniteNumber(x, 0), toFiniteNumber(y, 0), toFiniteNumber(z, 0));
        return null;
      }

      function setRotation(object, x, y, z) {
        if (!object || !object.rotation || typeof object.rotation.set !== "function") {
          throw new Error("mlRuntime.three.setRotation expects an object with rotation.set(x, y, z).");
        }
        object.rotation.set(toFiniteNumber(x, 0), toFiniteNumber(y, 0), toFiniteNumber(z, 0));
        return null;
      }

      function setScale(object, x, y, z) {
        if (!object || !object.scale || typeof object.scale.set !== "function") {
          throw new Error("mlRuntime.three.setScale expects an object with scale.set(x, y, z).");
        }
        object.scale.set(toFiniteNumber(x, 1), toFiniteNumber(y, 1), toFiniteNumber(z, 1));
        return null;
      }

      function createBoxGeometry(width, height, depth) {
        const THREE = ensureThree("createBoxGeometry");
        return new THREE.BoxGeometry(
          Math.max(0.0001, toFiniteNumber(width, 1)),
          Math.max(0.0001, toFiniteNumber(height, 1)),
          Math.max(0.0001, toFiniteNumber(depth, 1))
        );
      }

      function createPlaneGeometry(width, height) {
        const THREE = ensureThree("createPlaneGeometry");
        return new THREE.PlaneGeometry(
          Math.max(0.0001, toFiniteNumber(width, 1)),
          Math.max(0.0001, toFiniteNumber(height, 1))
        );
      }

      function createSphereGeometry(radius, widthSegments, heightSegments) {
        const THREE = ensureThree("createSphereGeometry");
        return new THREE.SphereGeometry(
          Math.max(0.0001, toFiniteNumber(radius, 0.5)),
          Math.trunc(clampFiniteNumber(widthSegments, 3, 128, 24)),
          Math.trunc(clampFiniteNumber(heightSegments, 2, 128, 16))
        );
      }

      // Upright cylinder centered on the origin; radiusTop 0 makes a cone.
      function createCylinderGeometry(radiusTop, radiusBottom, height, radialSegments) {
        const THREE = ensureThree("createCylinderGeometry");
        const top = Math.max(0, toFiniteNumber(radiusTop, 0.5));
        return new THREE.CylinderGeometry(
          top,
          Math.max(0, toFiniteNumber(radiusBottom, top)),
          Math.max(0.0001, toFiniteNumber(height, 1)),
          Math.trunc(clampFiniteNumber(radialSegments, 3, 128, 16))
        );
      }

      function dirnameOfUrl(url) {
        const text = coerceToString(url);
        const cut = Math.max(text.lastIndexOf("/"), text.lastIndexOf("\\"));
        if (cut < 0) {
          return "";
        }
        return text.slice(0, cut + 1);
      }

      function joinUrl(base, relative) {
        const rel = coerceToString(relative);
        if (!rel) {
          return coerceToString(base);
        }
        if (
          rel.indexOf("data:") === 0 ||
          rel.indexOf("blob:") === 0 ||
          rel.indexOf("http://") === 0 ||
          rel.indexOf("https://") === 0 ||
          rel.indexOf("/") === 0
        ) {
          return rel;
        }
        return coerceToString(base) + rel;
      }

      function decodeDataUri(uri) {
        const text = coerceToString(uri);
        const comma = text.indexOf(",");
        if (text.indexOf("data:") !== 0 || comma < 0) {
          return null;
        }
        const meta = text.slice(0, comma);
        const payload = text.slice(comma + 1);
        try {
          if (meta.indexOf(";base64") >= 0) {
            const binary = global.atob(payload);
            const bytes = new Uint8Array(binary.length);
            for (let i = 0; i < binary.length; i++) {
              bytes[i] = binary.charCodeAt(i);
            }
            return bytes.buffer;
          }
          const decoded = decodeURIComponent(payload);
          const bytes = new Uint8Array(decoded.length);
          for (let i = 0; i < decoded.length; i++) {
            bytes[i] = decoded.charCodeAt(i);
          }
          return bytes.buffer;
        } catch (_error) {
          return null;
        }
      }

      function runtimeFetch(url) {
        if (typeof global.fetch === "function") {
          return global.fetch(url);
        }
        return Promise.reject(new Error("fetch unavailable"));
      }

      function applyTextureColorSpace(THREE, texture) {
        if (texture && typeof THREE.SRGBColorSpace === "string") {
          texture.colorSpace = THREE.SRGBColorSpace;
        }
      }

      function applyTextureToMaterial(material, texture) {
        if (!material || !texture) {
          return;
        }
        material.map = texture;
        material.needsUpdate = true;
      }

      function bindTextureMap(material, mapOption) {
        const record = resolveTextureHandle(mapOption);
        if (record) {
          if (record.ready && record.texture) {
            applyTextureToMaterial(material, record.texture);
          } else {
            record.pendingMaterials.push(material);
          }
          return;
        }
        if (mapOption && mapOption.isTexture) {
          applyTextureToMaterial(material, mapOption);
        }
      }

      function finishTexture(record, THREE, image) {
        const TextureCtor = THREE.Texture;
        if (typeof TextureCtor !== "function") {
          record.ready = false;
          return;
        }
        const texture = new TextureCtor(image);
        texture.needsUpdate = true;
        applyTextureColorSpace(THREE, texture);
        record.texture = texture;
        record.ready = true;
        const pending = record.pendingMaterials.splice(0, record.pendingMaterials.length);
        pending.forEach((material) => applyTextureToMaterial(material, texture));
      }

      function startHtmlImageLoad(url, onOk, onFail) {
        const ImageCtor = typeof global.Image === "function" ? global.Image : null;
        if (!ImageCtor) {
          onFail();
          return;
        }
        try {
          const img = new ImageCtor();
          img.onload = function () {
            onOk(img);
          };
          img.onerror = function () {
            onFail();
          };
          img.src = url;
        } catch (_error) {
          onFail();
        }
      }

      function resolveTextureHandle(value) {
        if (!value || typeof value !== "object") {
          return null;
        }
        return value.__maldaThreeTexture ? value : null;
      }

      function createTexture(url) {
        const THREE = ensureThree("createTexture");
        const source = coerceToString(url);
        if (source === "") {
          return {
            __maldaThreeTexture: true,
            url: "",
            ready: false,
            texture: null,
            pendingMaterials: []
          };
        }

        const cached = state.textureCache.get(source);
        if (cached) {
          return cached;
        }

        const handle = {
          __maldaThreeTexture: true,
          url: source,
          ready: false,
          texture: null,
          pendingMaterials: []
        };
        state.textureCache.set(source, handle);
        startHtmlImageLoad(
          resolveAssetUrl(source),
          (image) => finishTexture(handle, THREE, image),
          () => {
            handle.ready = false;
            handle.texture = null;
          }
        );
        return handle;
      }

      function createStandardMaterial(options) {
        const THREE = ensureThree("createStandardMaterial");
        const safeOptions = options && typeof options === "object" && !Array.isArray(options)
          ? options
          : {};
        const params = {};
        Object.keys(safeOptions).forEach((key) => {
          if (key !== "map") {
            params[key] = safeOptions[key];
          }
        });
        const material = new THREE.MeshStandardMaterial(params);
        bindTextureMap(material, safeOptions.map);
        return material;
      }

      // up: optional [x, y, z] for the object's up direction before aiming
      // (cameras that look straight down, or roll, need it).
      function lookAt(object, x, y, z, up) {
        ensureThree("lookAt");
        if (object && object.target && (object.isDirectionalLight || object.isSpotLight)) {
          // A light shines toward its target, not along its own rotation.
          object.target.position.set(toFiniteNumber(x, 0), toFiniteNumber(y, 0), toFiniteNumber(z, 0));
          object.target.updateMatrixWorld();
          return null;
        }
        if (!object || typeof object.lookAt !== "function") {
          throw new Error("mlRuntime.three.lookAt expects an object with lookAt(x, y, z).");
        }
        if (Array.isArray(up) && object.up && typeof object.up.set === "function") {
          object.up.set(toFiniteNumber(up[0], 0), toFiniteNumber(up[1], 1), toFiniteNumber(up[2], 0));
        }
        object.lookAt(toFiniteNumber(x, 0), toFiniteNumber(y, 0), toFiniteNumber(z, 0));
        return null;
      }

      function emptyModelGroup(THREE, url) {
        const group = new THREE.Group();
        group.__maldaThreeModel = true;
        group.url = url;
        group.ready = false;
        return group;
      }

      function modelIsReady(handle) {
        return !!(handle && handle.__maldaThreeModel && handle.ready);
      }

      const GLTF_COMPONENT_BYTES = { 5120: 1, 5121: 1, 5122: 2, 5123: 2, 5125: 4, 5126: 4 };
      const GLTF_TYPE_COUNT = { SCALAR: 1, VEC2: 2, VEC3: 3, VEC4: 4, MAT4: 16 };

      function typedArrayForComponent(componentType, buffer, byteOffset, count) {
        if (componentType === 5126) return new Float32Array(buffer, byteOffset, count);
        if (componentType === 5123) return new Uint16Array(buffer, byteOffset, count);
        if (componentType === 5125) return new Uint32Array(buffer, byteOffset, count);
        if (componentType === 5121) return new Uint8Array(buffer, byteOffset, count);
        if (componentType === 5122) return new Int16Array(buffer, byteOffset, count);
        if (componentType === 5120) return new Int8Array(buffer, byteOffset, count);
        return null;
      }

      function loadBufferResource(spec, baseUrl, binChunk) {
        if (!spec) {
          return Promise.resolve(null);
        }
        if (!spec.uri && binChunk) {
          return Promise.resolve(binChunk);
        }
        const uri = coerceToString(spec.uri);
        if (!uri) {
          return Promise.resolve(binChunk || null);
        }
        const data = decodeDataUri(uri);
        if (data) {
          return Promise.resolve(data);
        }
        return runtimeFetch(joinUrl(baseUrl, uri))
          .then((response) => {
            if (!response || !response.ok) {
              return null;
            }
            return response.arrayBuffer();
          })
          .catch(() => null);
      }

      function accessorArray(json, buffers, accessorIndex) {
        const accessor = json.accessors && json.accessors[accessorIndex];
        if (!accessor) {
          return null;
        }
        const view = json.bufferViews && json.bufferViews[accessor.bufferView];
        if (!view) {
          return null;
        }
        const buffer = buffers[view.buffer];
        if (!buffer) {
          return null;
        }
        const componentBytes = GLTF_COMPONENT_BYTES[accessor.componentType];
        const typeCount = GLTF_TYPE_COUNT[accessor.type] || 1;
        if (!componentBytes) {
          return null;
        }
        const count = accessor.count || 0;
        const byteOffset = (view.byteOffset || 0) + (accessor.byteOffset || 0);
        const stride = view.byteStride || 0;
        const tightCount = count * typeCount;
        try {
          if (!stride || stride === componentBytes * typeCount) {
            return typedArrayForComponent(accessor.componentType, buffer, byteOffset, tightCount);
          }
          const packed = typedArrayForComponent(accessor.componentType, new ArrayBuffer(tightCount * componentBytes), 0, tightCount);
          if (!packed) {
            return null;
          }
          const src = new DataView(buffer);
          for (let i = 0; i < count; i++) {
            const start = byteOffset + i * stride;
            for (let c = 0; c < typeCount; c++) {
              const offset = start + c * componentBytes;
              let value = 0;
              if (accessor.componentType === 5126) value = src.getFloat32(offset, true);
              else if (accessor.componentType === 5123) value = src.getUint16(offset, true);
              else if (accessor.componentType === 5125) value = src.getUint32(offset, true);
              else if (accessor.componentType === 5121) value = src.getUint8(offset);
              packed[i * typeCount + c] = value;
            }
          }
          return packed;
        } catch (_error) {
          return null;
        }
      }

      function loadGltfTextures(THREE, json, baseUrl) {
        const images = Array.isArray(json.images) ? json.images : [];
        return Promise.all(images.map((image) => {
          const uri = image && image.uri ? coerceToString(image.uri) : "";
          if (!uri) {
            return Promise.resolve(null);
          }
          if (uri.indexOf("data:") === 0) {
            return new Promise((resolve) => {
              startHtmlImageLoad(uri, (img) => {
                const texture = new THREE.Texture(img);
                texture.needsUpdate = true;
                applyTextureColorSpace(THREE, texture);
                resolve(texture);
              }, () => resolve(null));
            });
          }
          return new Promise((resolve) => {
            startHtmlImageLoad(joinUrl(baseUrl, uri), (img) => {
              const texture = new THREE.Texture(img);
              texture.needsUpdate = true;
              applyTextureColorSpace(THREE, texture);
              resolve(texture);
            }, () => resolve(null));
          });
        })).then((loaded) => {
          const textures = Array.isArray(json.textures) ? json.textures : [];
          return textures.map((tex) => {
            const source = tex && typeof tex.source === "number" ? tex.source : 0;
            return loaded[source] || null;
          });
        });
      }

      function materialFromGltf(THREE, json, textures, materialIndex) {
        const spec = json.materials && json.materials[materialIndex] ? json.materials[materialIndex] : {};
        const pbr = spec.pbrMetallicRoughness && typeof spec.pbrMetallicRoughness === "object"
          ? spec.pbrMetallicRoughness
          : {};
        const params = {};
        if (Array.isArray(pbr.baseColorFactor) && pbr.baseColorFactor.length >= 3) {
          params.color = pbr.baseColorFactor.slice(0, 3);
        }
        if (pbr.roughnessFactor !== undefined) {
          params.roughness = pbr.roughnessFactor;
        }
        if (pbr.metallicFactor !== undefined) {
          params.metalness = pbr.metallicFactor;
        }
        const material = new THREE.MeshStandardMaterial(params);
        if (pbr.baseColorTexture && typeof pbr.baseColorTexture.index === "number") {
          const texture = textures[pbr.baseColorTexture.index];
          if (texture) {
            applyTextureToMaterial(material, texture);
          }
        }
        return material;
      }

      function buildGltfGroup(THREE, json, buffers, textures) {
        const root = new THREE.Group();
        const nodes = Array.isArray(json.nodes) ? json.nodes : [];
        const meshes = Array.isArray(json.meshes) ? json.meshes : [];

        function primitiveMesh(primitive) {
          if (!primitive || !primitive.attributes || primitive.attributes.POSITION === undefined) {
            return null;
          }
          const positions = accessorArray(json, buffers, primitive.attributes.POSITION);
          if (!positions) {
            return null;
          }
          const geometry = new THREE.BufferGeometry();
          geometry.setAttribute("position", new THREE.BufferAttribute(positions, 3));
          if (primitive.attributes.NORMAL !== undefined) {
            const normals = accessorArray(json, buffers, primitive.attributes.NORMAL);
            if (normals) {
              geometry.setAttribute("normal", new THREE.BufferAttribute(normals, 3));
            }
          }
          if (primitive.attributes.TEXCOORD_0 !== undefined) {
            const uvs = accessorArray(json, buffers, primitive.attributes.TEXCOORD_0);
            if (uvs) {
              geometry.setAttribute("uv", new THREE.BufferAttribute(uvs, 2));
            }
          }
          if (primitive.indices !== undefined && primitive.indices !== null) {
            const indices = accessorArray(json, buffers, primitive.indices);
            if (indices) {
              geometry.setIndex(new THREE.BufferAttribute(indices, 1));
            }
          }
          const material = materialFromGltf(THREE, json, textures, primitive.material);
          return new THREE.Mesh(geometry, material);
        }

        function nodeObject(node) {
          const local = new THREE.Group();
          if (node && Array.isArray(node.translation) && node.translation.length >= 3) {
            local.position.set(
              toFiniteNumber(node.translation[0], 0),
              toFiniteNumber(node.translation[1], 0),
              toFiniteNumber(node.translation[2], 0)
            );
          }
          if (node && Array.isArray(node.scale) && node.scale.length >= 3) {
            local.scale.set(
              toFiniteNumber(node.scale[0], 1),
              toFiniteNumber(node.scale[1], 1),
              toFiniteNumber(node.scale[2], 1)
            );
          }
          if (node && typeof node.mesh === "number" && meshes[node.mesh]) {
            const primitives = meshes[node.mesh].primitives || [];
            primitives.forEach((primitive) => {
              const mesh = primitiveMesh(primitive);
              if (mesh) {
                local.add(mesh);
              }
            });
          }
          if (node && Array.isArray(node.children)) {
            node.children.forEach((childIndex) => {
              if (nodes[childIndex]) {
                local.add(nodeObject(nodes[childIndex]));
              }
            });
          }
          return local;
        }

        const sceneIndex = typeof json.scene === "number" ? json.scene : 0;
        const scene = json.scenes && json.scenes[sceneIndex] ? json.scenes[sceneIndex] : null;
        const sceneNodes = scene && Array.isArray(scene.nodes) ? scene.nodes : nodes.map((_, i) => i);
        sceneNodes.forEach((index) => {
          if (nodes[index]) {
            root.add(nodeObject(nodes[index]));
          }
        });
        return root;
      }

      function parseGltfJson(THREE, json, baseUrl, binChunk) {
        const bufferSpecs = Array.isArray(json.buffers) ? json.buffers : [{}];
        return Promise.all(bufferSpecs.map((spec, index) => loadBufferResource(spec, baseUrl, index === 0 ? binChunk : null)))
          .then((buffers) => {
            if (buffers.some((item, index) => !item && bufferSpecs[index])) {
              return null;
            }
            return loadGltfTextures(THREE, json, baseUrl).then((textures) => buildGltfGroup(THREE, json, buffers, textures));
          });
      }

      function parseGlb(THREE, arrayBuffer, baseUrl) {
        const view = new DataView(arrayBuffer);
        if (view.byteLength < 12 || view.getUint32(0, true) !== 0x46546C67) {
          return Promise.resolve(null);
        }
        let offset = 12;
        let json = null;
        let binChunk = null;
        while (offset + 8 <= view.byteLength) {
          const chunkLength = view.getUint32(offset, true);
          const chunkType = view.getUint32(offset + 4, true);
          const start = offset + 8;
          const end = start + chunkLength;
          if (end > view.byteLength) {
            break;
          }
          if (chunkType === 0x4E4F534A) {
            const bytes = new Uint8Array(arrayBuffer, start, chunkLength);
            let text = "";
            for (let i = 0; i < bytes.length; i++) {
              text += String.fromCharCode(bytes[i]);
            }
            try {
              json = JSON.parse(text);
            } catch (_error) {
              return Promise.resolve(null);
            }
          } else if (chunkType === 0x004E4942) {
            binChunk = arrayBuffer.slice(start, end);
          }
          offset = end;
        }
        if (!json) {
          return Promise.resolve(null);
        }
        return parseGltfJson(THREE, json, baseUrl, binChunk);
      }

      function loadGLTF(url) {
        const THREE = ensureThree("loadGLTF");
        const source = coerceToString(url);
        if (source === "") {
          return emptyModelGroup(THREE, "");
        }
        const cached = state.modelCache.get(source);
        if (cached) {
          return cached;
        }

        const group = emptyModelGroup(THREE, source);
        state.modelCache.set(source, group);

        const resolved = resolveAssetUrl(source);
        const lower = resolved.toLowerCase();
        runtimeFetch(resolved)
          .then((response) => {
            if (!response || !response.ok) {
              return null;
            }
            const contentType = response.headers && typeof response.headers.get === "function"
              ? coerceToString(response.headers.get("content-type"))
              : "";
            if (lower.endsWith(".glb") || contentType.indexOf("gltf-binary") >= 0) {
              return response.arrayBuffer().then((buffer) => parseGlb(THREE, buffer, dirnameOfUrl(resolved)));
            }
            return response.json().then((json) => parseGltfJson(THREE, json, dirnameOfUrl(resolved), null));
          })
          .then((root) => {
            if (!root) {
              group.ready = false;
              return;
            }
            group.add(root);
            group.ready = true;
          })
          .catch(() => {
            group.ready = false;
          });

        return group;
      }

      function wrapUniformValue(THREE, value) {
        const textureHandle = resolveTextureHandle(value);
        if (textureHandle) {
          return textureHandle.texture;
        }
        if (Array.isArray(value)) {
          const x = toFiniteNumber(value[0], 0);
          const y = toFiniteNumber(value[1], 0);
          const z = toFiniteNumber(value[2], 0);
          const w = toFiniteNumber(value[3], 0);
          if (value.length <= 1) return x;
          if (value.length === 2) return new THREE.Vector2(x, y);
          if (value.length === 3) return new THREE.Vector3(x, y, z);
          return new THREE.Vector4(x, y, z, w);
        }
        if (typeof value === "string") {
          const text = coerceToString(value).trim();
          if (text.charAt(0) === "#") {
            return new THREE.Color(text);
          }
        }
        return value;
      }

      const uniformArrayWidths = { float: 1, int: 1, bool: 1, vec2: 2, vec3: 3, vec4: 4, ivec2: 2, ivec3: 3, ivec4: 4 };

      // Reads `uniform T name[N];` from the shader sources so setUniform knows
      // that a flat list of 8 numbers is a float[8], not a vec4. N may be a
      // literal or a `const int` declared in the same sources.
      function parseUniformArrays(sources) {
        const text = sources.join("\n");
        const consts = {};
        const constPattern = /\bconst\s+int\s+([A-Za-z_]\w*)\s*=\s*(\d+)\s*;/g;
        let match;
        while ((match = constPattern.exec(text)) !== null) {
          consts[match[1]] = parseInt(match[2], 10);
        }
        const arrays = {};
        const uniformPattern = /\buniform\s+(?:(?:lowp|mediump|highp)\s+)?([A-Za-z_]\w*)\s+([A-Za-z_]\w*)\s*\[\s*([A-Za-z_]\w*|\d+)\s*\]/g;
        while ((match = uniformPattern.exec(text)) !== null) {
          const width = uniformArrayWidths[match[1]];
          const size = /^\d+$/.test(match[3]) ? parseInt(match[3], 10) : consts[match[3]];
          if (width === undefined || !(size > 0)) continue;
          arrays[match[2]] = { type: match[1], width, size };
        }
        return arrays;
      }

      function createUniformArray(THREE, info) {
        const items = new Array(info.size);
        for (let i = 0; i < info.size; i++) {
          if (info.width === 1) items[i] = 0;
          else if (info.width === 2) items[i] = new THREE.Vector2(0, 0);
          else if (info.width === 3) items[i] = new THREE.Vector3(0, 0, 0);
          else items[i] = new THREE.Vector4(0, 0, 0, 0);
        }
        return items;
      }

      // Copies `value` into an existing uniform array in place. Accepts nested
      // ([[x, y, z], ...]) or flat ([x, y, z, x, y, z, ...]) lists; entries past
      // the end of `value` are zeroed.
      function fillUniformArray(items, info, value) {
        const src = Array.isArray(value) ? value : [value];
        const nested = src.length > 0 && Array.isArray(src[0]);
        for (let i = 0; i < info.size; i++) {
          const parts = [0, 0, 0, 0];
          for (let c = 0; c < info.width; c++) {
            const raw = nested
              ? (Array.isArray(src[i]) ? src[i][c] : undefined)
              : src[i * info.width + c];
            parts[c] = toFiniteNumber(raw, 0);
          }
          if (info.width === 1) items[i] = info.type === "float" ? parts[0] : Math.trunc(parts[0]);
          else items[i].set(parts[0], parts[1], parts[2], parts[3]);
        }
        return items;
      }

      function toShaderUniforms(THREE, uniforms, arrays) {
        const result = {};
        const safeUniforms = uniforms && typeof uniforms === "object" && !Array.isArray(uniforms) ? uniforms : {};
        Object.keys(safeUniforms).forEach((key) => {
          let raw = safeUniforms[key];
          if (raw && typeof raw === "object" && !Array.isArray(raw) && Object.prototype.hasOwnProperty.call(raw, "value")) {
            raw = raw.value;
          }
          const info = arrays[key];
          result[key] = info
            ? { value: fillUniformArray(createUniformArray(THREE, info), info, raw) }
            : { value: wrapUniformValue(THREE, raw) };
        });
        Object.keys(arrays).forEach((key) => {
          if (!result[key]) {
            result[key] = { value: createUniformArray(THREE, arrays[key]) };
          }
        });
        return result;
      }

      function createShaderMaterial(options) {
        const THREE = ensureThree("createShaderMaterial");
        const safeOptions = options && typeof options === "object" && !Array.isArray(options) ? options : {};
        const vertexShader = coerceToString(safeOptions.vertexShader);
        const fragmentShader = coerceToString(safeOptions.fragmentShader);
        if (!vertexShader) {
          throw new Error("mlRuntime.three.createShaderMaterial requires options.vertexShader (GLSL string).");
        }
        if (!fragmentShader) {
          throw new Error("mlRuntime.three.createShaderMaterial requires options.fragmentShader (GLSL string).");
        }
        if (typeof THREE.ShaderMaterial !== "function") {
          throw new Error("mlRuntime.three.createShaderMaterial requires THREE.ShaderMaterial on the loaded three.js bundle.");
        }

        const arrays = parseUniformArrays([vertexShader, fragmentShader]);
        const material = new THREE.ShaderMaterial({
          vertexShader,
          fragmentShader,
          uniforms: toShaderUniforms(THREE, safeOptions.uniforms, arrays)
        });
        material.__maldaUniformArrays = arrays;
        if (safeOptions.depthWrite === false) material.depthWrite = false;
        if (safeOptions.depthTest === false) material.depthTest = false;
        if (safeOptions.transparent === true) material.transparent = true;
        return material;
      }

      function copyPixelsToBuffer(target, pixels, count) {
        const src = pixels && typeof pixels.length === "number" ? pixels : [];
        const n = Math.max(0, count);
        for (let i = 0; i < n; i++) {
          target[i] = toFiniteNumber(src[i], 0);
        }
      }

      function configureDataTexture(texture) {
        const THREE = ensureThree("createDataTexture");
        if (THREE.NearestFilter !== undefined) {
          texture.magFilter = THREE.NearestFilter;
          texture.minFilter = THREE.NearestFilter;
        }
        if (THREE.ClampToEdgeWrapping !== undefined) {
          texture.wrapS = THREE.ClampToEdgeWrapping;
          texture.wrapT = THREE.ClampToEdgeWrapping;
        }
        texture.generateMipmaps = false;
        if (THREE.NoColorSpace !== undefined) {
          texture.colorSpace = THREE.NoColorSpace;
        }
        texture.needsUpdate = true;
        return texture;
      }

      function createDataTexture(width, height, pixels, options) {
        const THREE = ensureThree("createDataTexture");
        if (typeof THREE.DataTexture !== "function") {
          throw new Error("mlRuntime.three.createDataTexture requires THREE.DataTexture on the loaded three.js bundle.");
        }
        const w = Math.max(1, coerceToInt(width));
        const h = Math.max(1, coerceToInt(height));
        const safeOptions = options && typeof options === "object" && !Array.isArray(options) ? options : {};
        const typeName = coerceToString(safeOptions.type).trim().toLowerCase();
        const useFloat = typeName === "" || typeName === "float" || typeName === "float32";
        const count = w * h * 4;
        let texture;
        if (useFloat) {
          if (THREE.FloatType === undefined || THREE.RGBAFormat === undefined) {
            throw new Error("mlRuntime.three.createDataTexture float textures require THREE.FloatType and THREE.RGBAFormat.");
          }
          const data = new Float32Array(count);
          copyPixelsToBuffer(data, pixels, count);
          texture = new THREE.DataTexture(data, w, h, THREE.RGBAFormat, THREE.FloatType);
        } else {
          const data = new Uint8Array(count);
          const src = pixels && typeof pixels.length === "number" ? pixels : [];
          for (let i = 0; i < count; i++) {
            const v = toFiniteNumber(src[i], 0);
            data[i] = v <= 1 && v >= 0 && src[i] !== undefined && Math.abs(v) <= 1
              ? Math.round(Math.max(0, Math.min(1, v)) * 255)
              : Math.max(0, Math.min(255, Math.round(v)));
          }
          const byteType = THREE.UnsignedByteType !== undefined ? THREE.UnsignedByteType : undefined;
          texture = byteType !== undefined
            ? new THREE.DataTexture(data, w, h, THREE.RGBAFormat, byteType)
            : new THREE.DataTexture(data, w, h, THREE.RGBAFormat);
        }
        configureDataTexture(texture);
        return {
          __maldaThreeTexture: true,
          url: "",
          ready: true,
          texture,
          pendingMaterials: [],
          width: w,
          height: h
        };
      }

      function updateDataTexture(handle, pixels) {
        ensureThree("updateDataTexture");
        const resolved = resolveTextureHandle(handle);
        if (!resolved || !resolved.texture || !resolved.texture.image || !resolved.texture.image.data) {
          throw new Error("mlRuntime.three.updateDataTexture expects a handle from three.createDataTexture or three.mandelbrotOrbit.");
        }
        const data = resolved.texture.image.data;
        copyPixelsToBuffer(data, pixels, data.length);
        resolved.texture.needsUpdate = true;
        return null;
      }

      function parseDecimalToFixed(text, fracBits) {
        const raw = coerceToString(text).trim();
        if (raw === "") {
          throw new Error("mlRuntime.three.mandelbrotOrbit requires a decimal real/imag string.");
        }
        let sign = 1n;
        let body = raw;
        if (body.charAt(0) === "-") {
          sign = -1n;
          body = body.slice(1);
        } else if (body.charAt(0) === "+") {
          body = body.slice(1);
        }
        const parts = body.split(".");
        const ip = parts[0] === "" || parts[0] === undefined ? "0" : parts[0];
        const fp = parts[1] === undefined ? "" : parts[1];
        if (!/^\d+$/.test(ip) || (fp.length > 0 && !/^\d+$/.test(fp))) {
          throw new Error("mlRuntime.three.mandelbrotOrbit real/imag must be decimal strings, for example \"-0.75\".");
        }
        const scale = 10n ** BigInt(fp.length);
        const mag = BigInt(ip) * scale + (fp.length === 0 ? 0n : BigInt(fp));
        return sign * ((mag << BigInt(fracBits)) / scale);
      }

      function fixedToFloat(value, fracBits) {
        const keep = 40;
        if (fracBits <= keep) {
          return Number(value) / Math.pow(2, fracBits);
        }
        const shift = BigInt(fracBits - keep);
        return Number(value >> shift) / Math.pow(2, keep);
      }

      // Host-side Mandelbrot reference orbit for perturbation shaders.
      // real/imag are decimal strings (MALDA IEEE doubles cannot hold a deep C).
      // Walks Z_{n+1} = Z_n^2 + C in BigInt fixed-point (256 fraction bits) and
      // packs each iterate as float RGBA (re, im, alive, 1) in a 1-row DataTexture.
      function mandelbrotOrbit(real, imag, maxIter) {
        const THREE = ensureThree("mandelbrotOrbit");
        if (typeof BigInt !== "function") {
          throw new Error("mlRuntime.three.mandelbrotOrbit requires JavaScript BigInt.");
        }
        const iters = Math.max(1, Math.min(2048, coerceToInt(maxIter)));
        const fracBits = 256;
        const cr = parseDecimalToFixed(real, fracBits);
        const ci = parseDecimalToFixed(imag, fracBits);
        const four = 4n << BigInt(fracBits);
        const pixels = new Float32Array((iters + 1) * 4);
        let zr = 0n;
        let zi = 0n;
        let escapedAt = iters + 1;
        for (let n = 0; n <= iters; n++) {
          const o = n * 4;
          pixels[o] = fixedToFloat(zr, fracBits);
          pixels[o + 1] = fixedToFloat(zi, fracBits);
          pixels[o + 2] = escapedAt <= n ? 0 : 1;
          pixels[o + 3] = 1;
          if (escapedAt <= n) {
            continue;
          }
          const zr2 = (zr * zr) >> BigInt(fracBits);
          const zi2 = (zi * zi) >> BigInt(fracBits);
          if (zr2 + zi2 > four) {
            escapedAt = n;
            pixels[o + 2] = 0;
            continue;
          }
          const zri = (zr * zi) >> BigInt(fracBits);
          const nr = zr2 - zi2 + cr;
          const ni = (zri << 1n) + ci;
          zr = nr;
          zi = ni;
        }
        const handle = createDataTexture(iters + 1, 1, pixels, { type: "float" });
        handle.escapedAt = escapedAt;
        handle.size = iters + 1;
        return handle;
      }

      function setUniform(material, name, value) {
        const THREE = ensureThree("setUniform");
        if (!material || typeof material !== "object" || !material.uniforms || typeof material.uniforms !== "object") {
          throw new Error("mlRuntime.three.setUniform expects a shader material created by three.createShaderMaterial.");
        }
        const key = coerceToString(name);
        if (!key) {
          throw new Error("mlRuntime.three.setUniform requires a uniform name.");
        }

        const current = material.uniforms[key];
        const arrayInfo = material.__maldaUniformArrays ? material.__maldaUniformArrays[key] : undefined;
        if (arrayInfo) {
          if (!current || !Array.isArray(current.value) || current.value.length !== arrayInfo.size) {
            material.uniforms[key] = { value: createUniformArray(THREE, arrayInfo) };
          }
          fillUniformArray(material.uniforms[key].value, arrayInfo, value);
          return null;
        }
        if (current && current.value && typeof current.value.set === "function" && Array.isArray(value)) {
          const args = value.map((item) => toFiniteNumber(item, 0));
          current.value.set.apply(current.value, args);
          return null;
        }
        if (current && current.value && current.value.isColor && typeof value === "string") {
          current.value.set(coerceToString(value));
          return null;
        }

        const wrapped = wrapUniformValue(THREE, value);
        if (current) {
          current.value = wrapped;
        } else {
          material.uniforms[key] = { value: wrapped };
        }
        return null;
      }

      function createOrthographicCamera(left, right, top, bottom, near, far) {
        const THREE = ensureThree("createOrthographicCamera");
        return new THREE.OrthographicCamera(
          toFiniteNumber(left, -1),
          toFiniteNumber(right, 1),
          toFiniteNumber(top, 1),
          toFiniteNumber(bottom, -1),
          toFiniteNumber(near, 0),
          Math.max(0.0001, toFiniteNumber(far, 1))
        );
      }

      function createMesh(geometry, material) {
        const THREE = ensureThree("createMesh");
        return new THREE.Mesh(geometry, material);
      }

      function createGroup() {
        const THREE = ensureThree("createGroup");
        return new THREE.Group();
      }

      function createDirectionalLight(color, intensity) {
        const THREE = ensureThree("createDirectionalLight");
        return new THREE.DirectionalLight(color || "#ffffff", clampFiniteNumber(intensity, 0, 100, 1));
      }

      function createAmbientLight(color, intensity) {
        const THREE = ensureThree("createAmbientLight");
        return new THREE.AmbientLight(color || "#ffffff", clampFiniteNumber(intensity, 0, 100, 1));
      }

      // One draw call for many copies of a mesh. Every instance starts at the
      // origin; place each with setInstance. Culling is off because instances
      // spread far past the base geometry's bounds.
      function createInstancedMesh(geometry, material, count) {
        const THREE = ensureThree("createInstancedMesh");
        if (typeof THREE.InstancedMesh !== "function") {
          throw new Error("mlRuntime.three.createInstancedMesh requires THREE.InstancedMesh on the loaded three.js bundle.");
        }
        const max = Math.max(1, Math.min(100000, coerceToInt(count)));
        const mesh = new THREE.InstancedMesh(geometry, material, max);
        if (mesh.instanceMatrix && typeof mesh.instanceMatrix.setUsage === "function" && THREE.DynamicDrawUsage !== undefined) {
          mesh.instanceMatrix.setUsage(THREE.DynamicDrawUsage);
        }
        mesh.frustumCulled = false;
        mesh.__maldaMaxCount = max;
        return mesh;
      }

      function requireInstancedMesh(mesh, apiName) {
        if (!mesh || !mesh.isInstancedMesh) {
          throw new Error("mlRuntime.three." + apiName + " expects a mesh from three.createInstancedMesh.");
        }
        return mesh.__maldaMaxCount || mesh.count;
      }

      function vectorOption(value, fallback) {
        if (Array.isArray(value)) {
          return [
            toFiniteNumber(value[0], fallback),
            toFiniteNumber(value[1], fallback),
            toFiniteNumber(value[2], fallback)
          ];
        }
        return null;
      }

      // options: { rotation: [rx, ry, rz] or ry, scale: s or [sx, sy, sz],
      // color: "#rrggbb" or [r, g, b] in 0..1 }.
      function setInstance(mesh, index, x, y, z, options) {
        const THREE = ensureThree("setInstance");
        const max = requireInstancedMesh(mesh, "setInstance");
        const i = coerceToInt(index);
        if (i < 0 || i >= max) {
          throw new Error("mlRuntime.three.setInstance index " + i + " is outside 0.." + (max - 1) + ".");
        }
        const opts = options && typeof options === "object" && !Array.isArray(options) ? options : {};
        if (!state.instanceScratch) {
          state.instanceScratch = new THREE.Object3D();
        }
        const scratch = state.instanceScratch;
        scratch.position.set(toFiniteNumber(x, 0), toFiniteNumber(y, 0), toFiniteNumber(z, 0));
        const rotation = vectorOption(opts.rotation, 0);
        if (rotation) {
          scratch.rotation.set(rotation[0], rotation[1], rotation[2]);
        } else {
          scratch.rotation.set(0, toFiniteNumber(opts.rotation, 0), 0);
        }
        const scale = vectorOption(opts.scale, 1);
        if (scale) {
          scratch.scale.set(scale[0], scale[1], scale[2]);
        } else {
          const uniform = toFiniteNumber(opts.scale, 1);
          scratch.scale.set(uniform, uniform, uniform);
        }
        scratch.updateMatrix();
        mesh.setMatrixAt(i, scratch.matrix);
        mesh.instanceMatrix.needsUpdate = true;

        if (opts.color !== undefined && opts.color !== null) {
          if (!state.colorScratch) {
            state.colorScratch = new THREE.Color();
          }
          const color = state.colorScratch;
          if (!mesh.instanceColor) {
            // three.js starts a new color buffer at black; start it at white so
            // instances without a color keep the material color.
            color.setRGB(1, 1, 1);
            for (let k = 0; k < max; k++) {
              mesh.setColorAt(k, color);
            }
          }
          if (Array.isArray(opts.color)) {
            color.setRGB(toFiniteNumber(opts.color[0], 1), toFiniteNumber(opts.color[1], 1), toFiniteNumber(opts.color[2], 1));
          } else {
            color.set(coerceToString(opts.color));
          }
          mesh.setColorAt(i, color);
          mesh.instanceColor.needsUpdate = true;
        }
        return null;
      }

      // Draw only the first count instances (0..the count given to createInstancedMesh).
      function setInstanceCount(mesh, count) {
        const max = requireInstancedMesh(mesh, "setInstanceCount");
        mesh.count = Math.max(0, Math.min(max, coerceToInt(count)));
        return null;
      }

      function setShadows(renderer, enabled) {
        const THREE = ensureThree("setShadows");
        const target = renderer || ensureRenderer("setShadows");
        const on = !(enabled === false || enabled === null);
        if (!target.shadowMap) {
          throw new Error("mlRuntime.three.setShadows expects a renderer from three.createRenderer.");
        }
        if (target.shadowMap.enabled !== on) {
          state.materialsDirty = true;
        }
        target.shadowMap.enabled = on;
        if (on && THREE.PCFSoftShadowMap !== undefined) {
          target.shadowMap.type = THREE.PCFSoftShadowMap;
        }
        return null;
      }

      // Sets castShadow / receiveShadow on the object and every child (groups
      // and glTF models included). receive defaults to cast.
      function setShadow(object, cast, receive) {
        if (!object || typeof object !== "object") {
          throw new Error("mlRuntime.three.setShadow expects a mesh, group, or model.");
        }
        const castOn = !(cast === false || cast === null || cast === undefined);
        const receiveOn = receive === undefined ? castOn : !(receive === false || receive === null);
        const apply = (node) => {
          if (node.isLight) return;
          if (node.receiveShadow !== receiveOn) {
            state.materialsDirty = true;
          }
          node.castShadow = castOn;
          node.receiveShadow = receiveOn;
        };
        if (typeof object.traverse === "function") {
          object.traverse(apply);
        } else {
          apply(object);
        }
        return null;
      }

      // Turns on shadows for a directional (or spot) light. options: extent
      // (half-size of the shadowed square around the target, default 10),
      // near / far, mapSize (256..4096, default 1024), bias, normalBias.
      function setLightShadow(light, options) {
        ensureThree("setLightShadow");
        if (!light || !light.isLight || !light.shadow) {
          throw new Error("mlRuntime.three.setLightShadow expects a light from three.createDirectionalLight.");
        }
        const opts = options && typeof options === "object" && !Array.isArray(options) ? options : {};
        const extent = clampFiniteNumber(opts.extent, 0.1, 100000, 10);
        const camera = light.shadow.camera;
        if (camera && camera.isOrthographicCamera) {
          camera.left = -extent;
          camera.right = extent;
          camera.top = extent;
          camera.bottom = -extent;
        }
        if (camera) {
          camera.near = clampFiniteNumber(opts.near, 0.001, 100000, 0.5);
          camera.far = Math.max(camera.near + 0.001, clampFiniteNumber(opts.far, 0.01, 1000000, extent * 6));
          if (typeof camera.updateProjectionMatrix === "function") {
            camera.updateProjectionMatrix();
          }
        }
        const mapSize = Math.pow(2, Math.round(Math.log2(clampFiniteNumber(opts.mapSize, 256, 4096, 1024))));
        if (light.shadow.mapSize.x !== mapSize) {
          light.shadow.mapSize.set(mapSize, mapSize);
          if (light.shadow.map && typeof light.shadow.map.dispose === "function") {
            light.shadow.map.dispose();
            light.shadow.map = null;
          }
        }
        light.shadow.bias = clampFiniteNumber(opts.bias, -1, 1, -0.0005);
        light.shadow.normalBias = clampFiniteNumber(opts.normalBias, 0, 10, 0.02);
        if (!light.castShadow) {
          state.materialsDirty = true;
        }
        light.castShadow = true;
        return null;
      }

      // Linear fog from near to far in world units. Pass null as the color to
      // clear it. Match the clear color so the horizon blends into the sky.
      function setFog(scene, color, near, far) {
        const THREE = ensureThree("setFog");
        if (!scene || !scene.isScene) {
          throw new Error("mlRuntime.three.setFog expects a scene from three.createScene.");
        }
        if (color === null || color === undefined || color === false) {
          if (scene.fog) {
            scene.fog = null;
            state.materialsDirty = true;
          }
          return null;
        }
        const fogNear = Math.max(0, toFiniteNumber(near, 10));
        const fogFar = Math.max(fogNear + 0.001, toFiniteNumber(far, 100));
        if (scene.fog && scene.fog.isFog) {
          scene.fog.color.set(coerceToString(color));
          scene.fog.near = fogNear;
          scene.fog.far = fogFar;
        } else {
          scene.fog = new THREE.Fog(coerceToString(color), fogNear, fogFar);
          state.materialsDirty = true;
        }
        return null;
      }

      // Exponential fog: visibility falls as exp(-(density * distance)^2).
      function setFogExp(scene, color, density) {
        const THREE = ensureThree("setFogExp");
        if (!scene || !scene.isScene) {
          throw new Error("mlRuntime.three.setFogExp expects a scene from three.createScene.");
        }
        if (color === null || color === undefined || color === false) {
          return setFog(scene, null);
        }
        const fogDensity = clampFiniteNumber(density, 0, 10, 0.02);
        if (scene.fog && scene.fog.isFogExp2) {
          scene.fog.color.set(coerceToString(color));
          scene.fog.density = fogDensity;
        } else {
          scene.fog = new THREE.FogExp2(coerceToString(color), fogDensity);
          state.materialsDirty = true;
        }
        return null;
      }

      // Shadow and fog switches change which shader three.js builds for a
      // material; flag every material in the scene so the next frame rebuilds.
      function refreshDirtyMaterials(scene) {
        if (!state.materialsDirty || typeof scene.traverse !== "function") return;
        state.materialsDirty = false;
        scene.traverse((node) => {
          const material = node.material;
          if (Array.isArray(material)) {
            material.forEach((m) => { if (m) m.needsUpdate = true; });
          } else if (material) {
            material.needsUpdate = true;
          }
        });
      }

      function add(parent, child) {
        if (!parent || typeof parent.add !== "function") {
          throw new Error("mlRuntime.three.add expects a parent object with add(child).");
        }
        parent.add(child);
        return child || null;
      }

      // options: { clear: false } draws over the current frame (color and
      // depth kept), for a second pass on top of a fullscreen shader.
      function render(renderer, scene, camera, options) {
        const targetRenderer = renderer || ensureRenderer("render");
        if (!scene || typeof scene !== "object") {
          throw new Error("mlRuntime.three.render requires a scene object.");
        }
        if (!camera || typeof camera !== "object") {
          throw new Error("mlRuntime.three.render requires a camera object.");
        }
        refreshDirtyMaterials(scene);
        const keep = options && typeof options === "object" && options.clear === false;
        if (keep && "autoClear" in targetRenderer) {
          const autoClear = targetRenderer.autoClear;
          targetRenderer.autoClear = false;
          try {
            targetRenderer.render(scene, camera);
          } finally {
            targetRenderer.autoClear = autoClear;
          }
        } else {
          targetRenderer.render(scene, camera);
        }
        return null;
      }

      function setRendererSize(renderer, width, height) {
        const targetRenderer = renderer || ensureRenderer("setRendererSize");
        const renderWidth = Math.max(1, coerceToInt(width));
        const renderHeight = Math.max(1, coerceToInt(height));
        targetRenderer.setSize(renderWidth, renderHeight, false);
        if (targetRenderer === state.renderer) {
          state.logicalWidth = renderWidth;
          state.logicalHeight = renderHeight;
        }
        if (targetRenderer.domElement) {
          targetRenderer.domElement.style.width = renderWidth + "px";
          targetRenderer.domElement.style.height = renderHeight + "px";
        }
        return null;
      }

      function setCameraAspect(camera, aspect) {
        if (!camera || typeof camera !== "object" || typeof camera.updateProjectionMatrix !== "function") {
          throw new Error("mlRuntime.three.setCameraAspect expects a camera object with updateProjectionMatrix().");
        }
        camera.aspect = Math.max(0.0001, toFiniteNumber(aspect, 1));
        camera.updateProjectionMatrix();
        return null;
      }

      function beginLoop(apiName, updateFn, renderFn) {
        ensureThree(apiName);
        ensureRenderer(apiName);
        requireBrowserApi("mlRuntime.three." + apiName);
        if (typeof window.requestAnimationFrame !== "function") {
          throw new Error("mlRuntime.three." + apiName + " requires window.requestAnimationFrame.");
        }
        if (state.running) {
          throw new Error("mlRuntime.three." + apiName + " cannot be called while a render loop is already running.");
        }
        if (typeof updateFn !== "function") {
          throw new Error("mlRuntime.three." + apiName + " requires updateFn(dtMs) to be a function.");
        }
        if (renderFn !== null && renderFn !== undefined && typeof renderFn !== "function") {
          throw new Error("mlRuntime.three." + apiName + " expected renderFn to be a function when provided.");
        }
      }

      function haltLoop() {
        state.running = false;
        state.rafId = null;
        state.lastTimestamp = null;
        state.fixedAccumulator = 0;
        state.fixedAlpha = 0;
      }

      function start(updateFn, renderFn) {
        beginLoop("start", updateFn, renderFn);

        state.running = true;
        state.lastTimestamp = null;
        state.fixedAlpha = 0;
        resetFrameStats();

        const frame = (timestamp) => {
          if (!state.running) return;

          try {
            const currentTimestamp = toFiniteNumber(timestamp, 0);
            const dtMs = state.lastTimestamp === null ? 0 : Math.max(0, currentTimestamp - state.lastTimestamp);
            state.lastTimestamp = currentTimestamp;
            sampleFrame(currentTimestamp);

            beginInputFrame();
            updateFn(dtMs);
            endInputFrame();
            if (typeof renderFn === "function") {
              renderFn();
            }
          } catch (error) {
            endInputFrame();
            haltLoop();
            throw error;
          }

          if (state.running) {
            state.rafId = window.requestAnimationFrame(frame);
          }
        };

        state.rafId = window.requestAnimationFrame(frame);
        return null;
      }

      // Same loop as game.startFixed: update runs at a fixed tick (default 60 Hz,
      // at most 5 catch-up ticks per frame), render once per animation frame.
      // getFixedAlpha() is how far render sits between the last tick and the next.
      function startFixed(updateFn, renderFn, tickMs) {
        if (typeof renderFn === "number" && (tickMs === undefined || tickMs === null)) {
          tickMs = renderFn;
          renderFn = undefined;
        }

        beginLoop("startFixed", updateFn, renderFn);

        const resolvedTick = tickMs === undefined || tickMs === null
          ? 1000 / 60
          : clampFiniteNumber(tickMs, 1, 1000, 1000 / 60);

        state.running = true;
        state.lastTimestamp = null;
        state.fixedAccumulator = 0;
        state.fixedTickMs = resolvedTick;
        state.fixedAlpha = 0;
        resetFrameStats();

        const maxUpdates = 5;
        const frame = (timestamp) => {
          if (!state.running) return;

          try {
            const currentTimestamp = toFiniteNumber(timestamp, 0);
            const dtMs = state.lastTimestamp === null ? 0 : Math.max(0, currentTimestamp - state.lastTimestamp);
            state.lastTimestamp = currentTimestamp;
            sampleFrame(currentTimestamp);
            state.fixedAccumulator += dtMs;

            let steps = 0;
            while (state.fixedAccumulator >= state.fixedTickMs && steps < maxUpdates) {
              state.fixedAccumulator -= state.fixedTickMs;
              steps += 1;
              beginInputFrame();
              try {
                updateFn(state.fixedTickMs);
              } finally {
                endInputFrame();
              }
            }
            if (steps >= maxUpdates) {
              state.fixedAccumulator = 0;
            }
            state.fixedAlpha = state.fixedAccumulator / state.fixedTickMs;

            if (typeof renderFn === "function") {
              renderFn();
            }
          } catch (error) {
            endInputFrame();
            haltLoop();
            throw error;
          }

          if (state.running) {
            state.rafId = window.requestAnimationFrame(frame);
          }
        };

        state.rafId = window.requestAnimationFrame(frame);
        return null;
      }

      function getFixedAlpha() {
        return state.fixedAlpha;
      }

      function stop() {
        requireBrowserApi("mlRuntime.three.stop");
        if (!state.running) {
          throw new Error("mlRuntime.three.stop cannot be called when the render loop is not running.");
        }

        if (state.rafId !== null && typeof window.cancelAnimationFrame === "function") {
          window.cancelAnimationFrame(state.rafId);
        }
        haltLoop();
        resetInputState();
        return null;
      }

      function isKeyDown(key) {
        return state.keysDown.has(normalizeKey(key));
      }

      function getMouseX() {
        return state.mouseX;
      }

      function getMouseY() {
        return state.mouseY;
      }

      function isMouseDown(button) {
        const mouseButton = button === null || button === undefined ? 0 : coerceToInt(button);
        return state.mouseButtonsDown.has(mouseButton);
      }

      function wasKeyPressed(key) {
        return state.keysPressed.has(normalizeKey(key));
      }

      function wasKeyReleased(key) {
        return state.keysReleased.has(normalizeKey(key));
      }

      function wasMousePressed(button) {
        const mouseButton = button === null || button === undefined ? 0 : coerceToInt(button);
        return state.mouseButtonsPressed.has(mouseButton);
      }

      function wasMouseReleased(button) {
        const mouseButton = button === null || button === undefined ? 0 : coerceToInt(button);
        return state.mouseButtonsReleased.has(mouseButton);
      }

      // ---- Geometry from buffers ----
      // Attributes come from buf.float32 buffers (kept as the attribute's own storage, so writing the
      // buffer and calling updateGeometry changes the mesh in place) or from float64 buffers / arrays
      // (copied). position, normal and color hold 3 numbers per vertex, uv 2, other names 1 unless
      // options.itemSizes says otherwise.
      const attributeItemSizes = { position: 3, normal: 3, color: 3, uv: 2 };

      function plainOptions(value) {
        return value && typeof value === "object" && !Array.isArray(value) && !ArrayBuffer.isView(value) ? value : {};
      }

      function toFloat32Attribute(name, value, apiName) {
        if (value instanceof Float32Array) return value;
        if (ArrayBuffer.isView(value) || Array.isArray(value)) {
          return Float32Array.from(value, (item) => toFiniteNumber(item, 0));
        }
        throw new Error("mlRuntime.three." + apiName + " attribute '" + name + "' must be a buffer (buf.float32 / buf.float64) or an array of numbers.");
      }

      function toIndexArray(value, vertexCount, apiName) {
        if (!ArrayBuffer.isView(value) && !Array.isArray(value)) {
          throw new Error("mlRuntime.three." + apiName + " index must be a buffer (buf.int32) or an array of vertex numbers.");
        }
        const indices = new Uint32Array(value.length);
        for (let i = 0; i < value.length; i++) {
          const index = Number(value[i]);
          if (!Number.isInteger(index) || index < 0 || index >= vertexCount) {
            throw new Error("mlRuntime.three." + apiName + " index " + i + " is " + value[i] + ", outside the " + vertexCount + " vertices.");
          }
          indices[i] = index;
        }
        return indices;
      }

      function itemSizeOf(name, options) {
        const sizes = plainOptions(options.itemSizes);
        if (sizes[name] !== undefined) return Math.max(1, Math.min(4, coerceToInt(sizes[name])));
        return attributeItemSizes[name] || 1;
      }

      function makeAttribute(THREE, name, values, itemSize, dynamic, apiName) {
        const array = toFloat32Attribute(name, values, apiName);
        if (array.length % itemSize !== 0) {
          throw new Error("mlRuntime.three." + apiName + " attribute '" + name + "' has " + array.length + " numbers, not a multiple of " + itemSize + ".");
        }
        const attribute = new THREE.BufferAttribute(array, itemSize);
        if (dynamic && typeof attribute.setUsage === "function") attribute.setUsage(THREE.DynamicDrawUsage);
        return attribute;
      }

      function refreshGeometry(geometry) {
        if (geometry.__maldaAutoNormals && geometry.getAttribute("position")) geometry.computeVertexNormals();
        geometry.computeBoundingBox();
        geometry.computeBoundingSphere();
      }

      // attributes: { "position": buf, "normal"?: buf, "color"?: buf, "uv"?: buf, "index"?: buf or array, other names }
      // options: { "computeNormals": true (when no normal is given), "dynamic": false, "itemSizes": { name: n } }
      function createBufferGeometry(attributes, options) {
        const THREE = ensureThree("createBufferGeometry");
        const source = plainOptions(attributes);
        const opts = plainOptions(options);
        if (source.position === undefined || source.position === null) {
          throw new Error("mlRuntime.three.createBufferGeometry requires a \"position\" buffer (3 numbers per vertex).");
        }
        const geometry = new THREE.BufferGeometry();
        const dynamic = opts.dynamic === true;
        Object.keys(source).forEach((name) => {
          if (name === "index" || source[name] === null || source[name] === undefined) return;
          geometry.setAttribute(name, makeAttribute(THREE, name, source[name], itemSizeOf(name, opts), dynamic, "createBufferGeometry"));
        });
        const vertexCount = geometry.getAttribute("position").count;
        if (source.index !== undefined && source.index !== null) {
          geometry.setIndex(new THREE.BufferAttribute(toIndexArray(source.index, vertexCount, "createBufferGeometry"), 1));
        }
        geometry.__maldaAutoNormals = !source.normal && opts.computeNormals !== false;
        geometry.__maldaItemSizes = plainOptions(opts.itemSizes);
        geometry.__maldaDynamic = dynamic;
        refreshGeometry(geometry);
        return geometry;
      }

      function requireGeometry(geometry, apiName) {
        if (!geometry || typeof geometry !== "object" || typeof geometry.getAttribute !== "function") {
          throw new Error("mlRuntime.three." + apiName + " expects a geometry (three.createBufferGeometry, or a mesh's geometry).");
        }
        return geometry;
      }

      // Marks an attribute changed after its buffer was written in place, or copies new values in
      // (a different length replaces the attribute). "index" takes a new index array.
      function updateGeometry(geometry, name, values) {
        const THREE = ensureThree("updateGeometry");
        requireGeometry(geometry, "updateGeometry");
        const key = coerceToString(name);
        if (key === "index") {
          if (values === undefined || values === null) {
            if (!geometry.index) throw new Error("mlRuntime.three.updateGeometry: the geometry has no index.");
            geometry.index.needsUpdate = true;
          } else {
            geometry.setIndex(new THREE.BufferAttribute(toIndexArray(values, geometry.getAttribute("position").count, "updateGeometry"), 1));
          }
          refreshGeometry(geometry);
          return null;
        }
        const attribute = geometry.getAttribute(key);
        if (values !== undefined && values !== null) {
          const array = toFloat32Attribute(key, values, "updateGeometry");
          if (attribute && attribute.array.length === array.length) {
            if (attribute.array !== array) attribute.array.set(array);
            attribute.needsUpdate = true;
          } else {
            const itemSize = attribute ? attribute.itemSize : itemSizeOf(key, { itemSizes: geometry.__maldaItemSizes });
            geometry.setAttribute(key, makeAttribute(THREE, key, array, itemSize, geometry.__maldaDynamic, "updateGeometry"));
          }
        } else if (attribute) {
          attribute.needsUpdate = true;
        } else {
          throw new Error("mlRuntime.three.updateGeometry: the geometry has no '" + key + "' attribute.");
        }
        if (key === "normal") geometry.__maldaAutoNormals = false;
        if (key === "position" || key === "normal") refreshGeometry(geometry);
        return null;
      }

      // The attribute's own storage as a float32 buffer: write it, then call updateGeometry.
      function getAttribute(geometry, name) {
        requireGeometry(geometry, "getAttribute");
        const attribute = geometry.getAttribute(coerceToString(name));
        if (!attribute) return null;
        if (!(attribute.array instanceof Float32Array)) {
          throw new Error("mlRuntime.three.getAttribute: '" + coerceToString(name) + "' is not stored as float32.");
        }
        return attribute.array;
      }

      // Draws only vertices (or indices) start .. start + count - 1; count null draws to the end.
      function setDrawRange(geometry, start, count) {
        requireGeometry(geometry, "setDrawRange");
        const first = Math.max(0, coerceToInt(start));
        geometry.setDrawRange(first, count === null || count === undefined ? Infinity : Math.max(0, coerceToInt(count)));
        return null;
      }

      function lineOrPointColor(THREE, geometry, opts, params) {
        if (opts.color !== undefined && opts.color !== null) params.color = new THREE.Color(coerceToString(opts.color));
        params.vertexColors = opts.vertexColors !== undefined ? opts.vertexColors === true : !!geometry.getAttribute("color");
        if (opts.opacity !== undefined) {
          params.opacity = clampFiniteNumber(opts.opacity, 0, 1, 1);
          params.transparent = params.opacity < 1;
        }
        return params;
      }

      // Pairs of vertices as segments; options.strip joins every vertex to the next instead.
      function createLines(geometry, options) {
        const THREE = ensureThree("createLines");
        requireGeometry(geometry, "createLines");
        const opts = plainOptions(options);
        const material = new THREE.LineBasicMaterial(lineOrPointColor(THREE, geometry, opts, {}));
        return opts.strip === true ? new THREE.Line(geometry, material) : new THREE.LineSegments(geometry, material);
      }

      // options: size (world units, or pixels with "sizeAttenuation": false), color, vertexColors, opacity
      function createPoints(geometry, options) {
        const THREE = ensureThree("createPoints");
        requireGeometry(geometry, "createPoints");
        const opts = plainOptions(options);
        const params = lineOrPointColor(THREE, geometry, opts, {
          size: Math.max(0, toFiniteNumber(opts.size, 1)),
          sizeAttenuation: opts.sizeAttenuation !== false
        });
        return new THREE.Points(geometry, new THREE.PointsMaterial(params));
      }

      // ---- Picking ----
      function vectorArray(vector) {
        return vector ? [vector.x, vector.y, vector.z] : null;
      }

      function hitRecord(hit) {
        let normal = null;
        if (hit.face && hit.face.normal) {
          normal = hit.face.normal.clone().transformDirection(hit.object.matrixWorld);
        }
        return markDict({
          object: hit.object,
          distance: hit.distance,
          point: vectorArray(hit.point),
          normal: vectorArray(normal),
          faceIndex: hit.faceIndex === undefined || hit.faceIndex === null ? null : hit.faceIndex,
          vertices: hit.face ? [hit.face.a, hit.face.b, hit.face.c] : null,
          index: hit.index === undefined || hit.index === null ? null : hit.index,
          instanceId: hit.instanceId === undefined || hit.instanceId === null ? null : hit.instanceId,
          uv: hit.uv ? [hit.uv.x, hit.uv.y] : null
        });
      }

      function intersect(THREE, raycaster, target, opts, apiName) {
        const objects = Array.isArray(target) ? target : [target];
        objects.forEach((object) => {
          if (!object || typeof object.updateMatrixWorld !== "function") {
            throw new Error("mlRuntime.three." + apiName + " expects a scene, an object or an array of objects to test.");
          }
          object.updateMatrixWorld(true);
        });
        raycaster.params.Line = Object.assign({}, raycaster.params.Line, { threshold: Math.max(0, toFiniteNumber(opts.lineThreshold, 0.1)) });
        raycaster.params.Points = Object.assign({}, raycaster.params.Points, { threshold: Math.max(0, toFiniteNumber(opts.pointThreshold, 0.1)) });
        raycaster.far = opts.far === undefined ? Infinity : Math.max(0, toFiniteNumber(opts.far, Infinity));
        const hits = raycaster.intersectObjects(objects, true).filter((hit) => isVisibleChain(hit.object));
        if (opts.all === true) return hits.map(hitRecord);
        return hits.length > 0 ? hitRecord(hits[0]) : null;
      }

      function isVisibleChain(object) {
        for (let node = object; node; node = node.parent) {
          if (node.visible === false) return false;
        }
        return true;
      }

      function raycasterFor(THREE) {
        if (!state.raycaster) state.raycaster = new THREE.Raycaster();
        return state.raycaster;
      }

      // The nearest object under renderer pixel (x, y) (the coordinates getMouseX / getMouseY give):
      // { object, distance, point, normal, faceIndex, vertices, index, instanceId, uv } or null.
      // options: all (every hit, nearest first), lineThreshold / pointThreshold (world units), far,
      // width / height (the pixel size x and y refer to; default the renderer's).
      function pick(camera, target, x, y, options) {
        const THREE = ensureThree("pick");
        if (!camera || !camera.isCamera) throw new Error("mlRuntime.three.pick expects a camera first.");
        const opts = plainOptions(options);
        const width = Math.max(1, toFiniteNumber(opts.width, state.logicalWidth));
        const height = Math.max(1, toFiniteNumber(opts.height, state.logicalHeight));
        const ndc = new THREE.Vector2((toFiniteNumber(x, 0) / width) * 2 - 1, 1 - (toFiniteNumber(y, 0) / height) * 2);
        camera.updateMatrixWorld(true);
        const raycaster = raycasterFor(THREE);
        raycaster.setFromCamera(ndc, camera);
        return intersect(THREE, raycaster, target, opts, "pick");
      }

      // Same hit record for a world-space ray from origin [x, y, z] along direction [x, y, z].
      function raycast(target, origin, direction, options) {
        const THREE = ensureThree("raycast");
        if (!Array.isArray(origin) || !Array.isArray(direction)) {
          throw new Error("mlRuntime.three.raycast expects origin and direction as [x, y, z] arrays.");
        }
        const dir = new THREE.Vector3(toFiniteNumber(direction[0], 0), toFiniteNumber(direction[1], 0), toFiniteNumber(direction[2], 0));
        if (dir.lengthSq() === 0) throw new Error("mlRuntime.three.raycast direction must not be zero.");
        const raycaster = raycasterFor(THREE);
        raycaster.set(new THREE.Vector3(toFiniteNumber(origin[0], 0), toFiniteNumber(origin[1], 0), toFiniteNumber(origin[2], 0)), dir.normalize());
        return intersect(THREE, raycaster, target, plainOptions(options), "raycast");
      }

      // ID-buffer pick: draws the scene once into a 1×1 target with each mesh, line, points object
      // (and each instance of an instanced mesh) in its own flat color and reads that pixel back.
      // Costs one draw of the scene whatever its size, and gives { object, instanceId } or null.
      function pickId(renderer, camera, scene, x, y) {
        const THREE = ensureThree("pickId");
        const targetRenderer = renderer || ensureRenderer("pickId");
        if (!scene || typeof scene.traverse !== "function") throw new Error("mlRuntime.three.pickId requires a scene.");
        if (!camera || !camera.isCamera) throw new Error("mlRuntime.three.pickId requires a camera.");
        const entries = [];
        const restore = [];
        let nextId = 1;
        const idColor = (id) => new THREE.Color().setRGB(((id >> 16) & 255) / 255, ((id >> 8) & 255) / 255, (id & 255) / 255, THREE.LinearSRGBColorSpace);
        scene.traverse((object) => {
          if (!(object.isMesh || object.isLine || object.isPoints) || !isVisibleChain(object)) return;
          const count = object.isInstancedMesh ? object.count : 1;
          const base = nextId;
          nextId += count;
          entries.push({ object, base, count });
          const flat = { toneMapped: false, fog: false };
          let material;
          if (object.isPoints) {
            const source = Array.isArray(object.material) ? object.material[0] : object.material;
            material = new THREE.PointsMaterial(Object.assign(flat, { size: source ? source.size : 1, sizeAttenuation: source ? source.sizeAttenuation : true }));
          } else if (object.isLine) {
            material = new THREE.LineBasicMaterial(flat);
          } else {
            material = new THREE.MeshBasicMaterial(Object.assign(flat, { side: THREE.DoubleSide }));
          }
          restore.push({ object, material: object.material, instanceColor: object.instanceColor });
          if (object.isInstancedMesh) {
            const colors = new Float32Array(Math.max(1, object.count) * 3);
            for (let i = 0; i < object.count; i++) {
              const c = idColor(base + i);
              colors[i * 3] = c.r; colors[i * 3 + 1] = c.g; colors[i * 3 + 2] = c.b;
            }
            object.instanceColor = new THREE.InstancedBufferAttribute(colors, 3);
            material.color = new THREE.Color(1, 1, 1);
          } else {
            material.color = idColor(base);
          }
          object.material = material;
        });
        const target = state.pickTarget || (state.pickTarget = new THREE.WebGLRenderTarget(1, 1));
        const size = new THREE.Vector2();
        targetRenderer.getSize(size);
        const savedTarget = targetRenderer.getRenderTarget();
        const savedClear = targetRenderer.getClearColor(new THREE.Color());
        const savedAlpha = targetRenderer.getClearAlpha();
        const savedBackground = scene.background;
        const savedOverride = scene.overrideMaterial;
        const pixel = new Uint8Array(4);
        try {
          scene.background = null;
          scene.overrideMaterial = null;
          camera.setViewOffset(size.x, size.y, Math.floor(toFiniteNumber(x, 0)), Math.floor(toFiniteNumber(y, 0)), 1, 1);
          targetRenderer.setRenderTarget(target);
          targetRenderer.setClearColor(0x000000, 1);
          targetRenderer.clear();
          targetRenderer.render(scene, camera);
          targetRenderer.readRenderTargetPixels(target, 0, 0, 1, 1, pixel);
        } finally {
          camera.clearViewOffset();
          targetRenderer.setRenderTarget(savedTarget);
          targetRenderer.setClearColor(savedClear, savedAlpha);
          scene.background = savedBackground;
          scene.overrideMaterial = savedOverride;
          restore.forEach((item) => {
            if (item.object.material && typeof item.object.material.dispose === "function") item.object.material.dispose();
            item.object.material = item.material;
            if (item.object.isInstancedMesh) item.object.instanceColor = item.instanceColor;
          });
        }
        const id = (pixel[0] << 16) | (pixel[1] << 8) | pixel[2];
        if (id === 0) return null;
        const entry = entries.find((item) => id >= item.base && id < item.base + item.count);
        if (!entry) return null;
        return markDict({ object: entry.object, instanceId: entry.object.isInstancedMesh ? id - entry.base : null });
      }

      // ---- Camera controls ----
      // Orbit around a target: left drag orbits, right drag / shift + drag / two fingers pan, the wheel
      // and a pinch zoom. Programs can drive the same moves (orbitControls, panControls, zoomControls).
      function requireControls(controls, apiName) {
        if (!controls || !controls.__maldaOrbitControls) {
          throw new Error("mlRuntime.three." + apiName + " expects controls made by three.createOrbitControls.");
        }
        return controls;
      }

      function applyControls(controls) {
        const THREE = ensureThree("orbitControls");
        const s = controls.spherical;
        s.radius = Math.min(controls.maxDistance, Math.max(controls.minDistance, s.radius));
        s.phi = Math.min(controls.maxPolarAngle, Math.max(controls.minPolarAngle, s.phi));
        s.makeSafe();
        const offset = new THREE.Vector3().setFromSpherical(s);
        const camera = controls.camera;
        camera.position.copy(controls.target).add(offset);
        camera.lookAt(controls.target);
        camera.updateMatrixWorld(true);
      }

      function viewHeightAt(camera, distance) {
        return 2 * distance * Math.tan((camera.fov * Math.PI / 180) / 2);
      }

      function createOrbitControls(camera, options) {
        const THREE = ensureThree("createOrbitControls");
        if (!camera || !camera.isCamera) throw new Error("mlRuntime.three.createOrbitControls expects a camera.");
        const opts = plainOptions(options);
        const t = Array.isArray(opts.target) ? opts.target : [0, 0, 0];
        const target = new THREE.Vector3(toFiniteNumber(t[0], 0), toFiniteNumber(t[1], 0), toFiniteNumber(t[2], 0));
        const spherical = new THREE.Spherical().setFromVector3(camera.position.clone().sub(target));
        if (spherical.radius === 0) spherical.radius = 1;
        const controls = {
          __maldaOrbitControls: true,
          camera,
          perspective: camera.isPerspectiveCamera ? camera : null,
          orthographic: camera.isOrthographicCamera ? camera : null,
          target,
          spherical,
          enabled: opts.enabled !== false,
          rotateSpeed: toFiniteNumber(opts.rotateSpeed, 1),
          panSpeed: toFiniteNumber(opts.panSpeed, 1),
          zoomSpeed: toFiniteNumber(opts.zoomSpeed, 1),
          minDistance: Math.max(0.000001, toFiniteNumber(opts.minDistance, 0.01)),
          maxDistance: Math.max(0.000001, toFiniteNumber(opts.maxDistance, Infinity)),
          minPolarAngle: clampFiniteNumber(opts.minPolarAngle, 0, Math.PI, 0),
          maxPolarAngle: clampFiniteNumber(opts.maxPolarAngle, 0, Math.PI, Math.PI),
          pointers: new Map(),
          mode: null,
          moved: false,
          element: null,
          listeners: null
        };
        applyControls(controls);
        if (state.domElement && typeof state.domElement.addEventListener === "function") {
          attachControls(controls, state.domElement);
        }
        return controls;
      }

      function controlsViewHeight(controls) {
        const camera = controls.camera;
        if (camera.isOrthographicCamera) return (camera.top - camera.bottom) / camera.zoom;
        return viewHeightAt(camera, controls.spherical.radius);
      }

      function attachControls(controls, element) {
        const onPointerDown = (event) => {
          if (!controls.enabled) return;
          controls.pointers.set(event.pointerId, { x: event.clientX, y: event.clientY });
          if (typeof element.setPointerCapture === "function") {
            try { element.setPointerCapture(event.pointerId); } catch (_error) { /* not capturable */ }
          }
          if (controls.pointers.size === 1) {
            controls.moved = false;
            controls.mode = event.button === 2 || event.button === 1 || event.shiftKey || event.ctrlKey || event.metaKey ? "pan" : "orbit";
          } else {
            controls.mode = "pinch";
          }
        };
        const onPointerMove = (event) => {
          const last = controls.pointers.get(event.pointerId);
          if (!controls.enabled || !last) return;
          const before = Array.from(controls.pointers.values()).map((p) => ({ x: p.x, y: p.y }));
          const dx = event.clientX - last.x;
          const dy = event.clientY - last.y;
          controls.pointers.set(event.pointerId, { x: event.clientX, y: event.clientY });
          if (Math.abs(dx) + Math.abs(dy) > 0) controls.moved = true;
          const rect = typeof element.getBoundingClientRect === "function" ? element.getBoundingClientRect() : { height: state.logicalHeight };
          const pixels = Math.max(1, rect.height || state.logicalHeight);
          if (controls.mode === "orbit") {
            orbitControls(controls, -2 * Math.PI * dx / pixels * controls.rotateSpeed, -2 * Math.PI * dy / pixels * controls.rotateSpeed);
          } else if (controls.mode === "pan") {
            const perPixel = controlsViewHeight(controls) / pixels * controls.panSpeed;
            panControls(controls, -dx * perPixel, dy * perPixel);
          } else if (controls.mode === "pinch" && before.length >= 2) {
            const after = Array.from(controls.pointers.values());
            const spread = (points) => Math.hypot(points[0].x - points[1].x, points[0].y - points[1].y);
            const oldSpread = spread(before);
            if (oldSpread > 0) zoomControls(controls, spread(after) / oldSpread);
            const perPixel = controlsViewHeight(controls) / pixels * controls.panSpeed;
            panControls(controls, -dx / 2 * perPixel, dy / 2 * perPixel);
          }
        };
        const onPointerUp = (event) => {
          controls.pointers.delete(event.pointerId);
          if (typeof element.releasePointerCapture === "function") {
            try { element.releasePointerCapture(event.pointerId); } catch (_error) { /* already released */ }
          }
          controls.mode = controls.pointers.size === 0 ? null : (controls.pointers.size === 1 ? "orbit" : "pinch");
        };
        const onWheel = (event) => {
          if (!controls.enabled) return;
          if (typeof event.preventDefault === "function") event.preventDefault();
          zoomControls(controls, Math.pow(0.95, toFiniteNumber(event.deltaY, 0) / 100 * controls.zoomSpeed * 4));
        };
        const onContextMenu = (event) => {
          if (typeof event.preventDefault === "function") event.preventDefault();
        };
        element.addEventListener("pointerdown", onPointerDown);
        element.addEventListener("pointermove", onPointerMove);
        element.addEventListener("pointerup", onPointerUp);
        element.addEventListener("pointercancel", onPointerUp);
        element.addEventListener("wheel", onWheel, { passive: false });
        element.addEventListener("contextmenu", onContextMenu);
        controls.element = element;
        controls.listeners = { onPointerDown, onPointerMove, onPointerUp, onWheel, onContextMenu };
      }

      // Turns the camera around the target: azimuth (left/right) and polar (up/down) in radians.
      function orbitControls(controls, azimuth, polar) {
        requireControls(controls, "orbitControls");
        controls.spherical.theta += toFiniteNumber(azimuth, 0);
        controls.spherical.phi += toFiniteNumber(polar, 0);
        applyControls(controls);
        return null;
      }

      // Moves camera and target together, dx along the view's right and dy along its up, in world units.
      function panControls(controls, dx, dy) {
        const THREE = ensureThree("panControls");
        requireControls(controls, "panControls");
        const camera = controls.camera;
        camera.updateMatrixWorld(true);
        const right = new THREE.Vector3().setFromMatrixColumn(camera.matrixWorld, 0);
        const up = new THREE.Vector3().setFromMatrixColumn(camera.matrixWorld, 1);
        controls.target.addScaledVector(right, toFiniteNumber(dx, 0)).addScaledVector(up, toFiniteNumber(dy, 0));
        applyControls(controls);
        return null;
      }

      // factor > 1 zooms in (2 halves the distance, or doubles an orthographic zoom).
      function zoomControls(controls, factor) {
        requireControls(controls, "zoomControls");
        const amount = toFiniteNumber(factor, 1);
        if (amount <= 0) throw new Error("mlRuntime.three.zoomControls factor must be greater than 0.");
        if (controls.camera.isOrthographicCamera) {
          controls.camera.zoom = Math.max(0.000001, controls.camera.zoom * amount);
          controls.camera.updateProjectionMatrix();
        } else {
          controls.spherical.radius /= amount;
        }
        applyControls(controls);
        return null;
      }

      function setControlsTarget(controls, x, y, z) {
        requireControls(controls, "setControlsTarget");
        const position = controls.camera.position.clone();
        controls.target.set(toFiniteNumber(x, 0), toFiniteNumber(y, 0), toFiniteNumber(z, 0));
        controls.spherical.setFromVector3(position.sub(controls.target));
        if (controls.spherical.radius === 0) controls.spherical.radius = controls.minDistance;
        applyControls(controls);
        return null;
      }

      function setControlsEnabled(controls, enabled) {
        requireControls(controls, "setControlsEnabled").enabled = enabled !== false;
        if (!controls.enabled) {
          controls.pointers.clear();
          controls.mode = null;
        }
        return null;
      }

      // True when the latest press dragged the view: a click that ended a drag is not a pick.
      function controlsMoved(controls) {
        return !!requireControls(controls, "controlsMoved").moved;
      }

      function getControlsCamera(controls) {
        return requireControls(controls, "getControlsCamera").camera;
      }

      function disposeControls(controls) {
        requireControls(controls, "disposeControls");
        const element = controls.element;
        const l = controls.listeners;
        if (element && l && typeof element.removeEventListener === "function") {
          element.removeEventListener("pointerdown", l.onPointerDown);
          element.removeEventListener("pointermove", l.onPointerMove);
          element.removeEventListener("pointerup", l.onPointerUp);
          element.removeEventListener("pointercancel", l.onPointerUp);
          element.removeEventListener("wheel", l.onWheel);
          element.removeEventListener("contextmenu", l.onContextMenu);
        }
        controls.element = null;
        controls.listeners = null;
        return null;
      }

      // Aims controls (or a bare camera) at an object's bounds so it fills the view; margin 1.2 leaves 20%.
      function fitToBounds(controlsOrCamera, object, margin) {
        const THREE = ensureThree("fitToBounds");
        if (!object || typeof object.updateMatrixWorld !== "function") throw new Error("mlRuntime.three.fitToBounds expects an object to frame.");
        object.updateMatrixWorld(true);
        const box = new THREE.Box3().setFromObject(object);
        if (box.isEmpty()) return null;
        const sphere = box.getBoundingSphere(new THREE.Sphere());
        const radius = Math.max(sphere.radius, 0.000001) * Math.max(0.01, toFiniteNumber(margin, 1.2));
        const controls = controlsOrCamera && controlsOrCamera.__maldaOrbitControls ? controlsOrCamera : null;
        const camera = controls ? controls.camera : controlsOrCamera;
        if (!camera || !camera.isCamera) throw new Error("mlRuntime.three.fitToBounds expects orbit controls or a camera.");
        let distance;
        if (camera.isPerspectiveCamera) {
          const vertical = (camera.fov * Math.PI / 180) / 2;
          const horizontal = Math.atan(Math.tan(vertical) * camera.aspect);
          distance = radius / Math.sin(Math.min(vertical, horizontal));
        } else {
          distance = radius * 3;
          const width = camera.right - camera.left;
          const height = camera.top - camera.bottom;
          camera.zoom = Math.min(width, height) / (2 * radius);
        }
        camera.near = Math.min(camera.near, Math.max(distance - radius * 2, distance / 1000));
        camera.far = Math.max(camera.far, distance + radius * 2);
        camera.updateProjectionMatrix();
        if (controls) {
          controls.target.copy(sphere.center);
          controls.spherical.radius = Math.max(controls.minDistance, Math.min(controls.maxDistance, distance));
          applyControls(controls);
        } else {
          const direction = new THREE.Vector3();
          camera.getWorldDirection(direction);
          camera.position.copy(sphere.center).addScaledVector(direction, -distance);
          camera.lookAt(sphere.center);
          camera.updateMatrixWorld(true);
        }
        return null;
      }

      // Switches the controls' camera between "perspective" and "orthographic", keeping what is seen at
      // the target the same size. Returns the camera to render with now.
      function setProjection(controls, kind) {
        const THREE = ensureThree("setProjection");
        requireControls(controls, "setProjection");
        const wanted = coerceToString(kind).toLowerCase();
        if (wanted !== "perspective" && wanted !== "orthographic") {
          throw new Error("mlRuntime.three.setProjection kind must be \"perspective\" or \"orthographic\".");
        }
        const current = controls.camera;
        if ((wanted === "perspective") === !!current.isPerspectiveCamera) return current;
        let next;
        if (wanted === "orthographic") {
          const height = viewHeightAt(current, controls.spherical.radius);
          const aspect = current.aspect || 1;
          next = controls.orthographic || new THREE.OrthographicCamera(-1, 1, 1, -1, 0.01, 1000);
          next.left = -height * aspect / 2;
          next.right = height * aspect / 2;
          next.top = height / 2;
          next.bottom = -height / 2;
          next.zoom = 1;
          next.near = current.near;
          next.far = current.far;
          controls.orthographic = next;
        } else {
          next = controls.perspective || new THREE.PerspectiveCamera(50, (current.right - current.left) / (current.top - current.bottom), current.near, current.far);
          const height = (current.top - current.bottom) / current.zoom;
          controls.spherical.radius = height / (2 * Math.tan((next.fov * Math.PI / 180) / 2));
          next.near = Math.min(next.near, current.near > 0 ? current.near : next.near);
          next.far = Math.max(next.far, current.far);
          controls.perspective = next;
        }
        next.up.copy(current.up);
        next.updateProjectionMatrix();
        controls.camera = next;
        applyControls(controls);
        return next;
      }

      // ---- Render targets and readback ----
      function createRenderTarget(width, height, options) {
        const THREE = ensureThree("createRenderTarget");
        const opts = plainOptions(options);
        const target = new THREE.WebGLRenderTarget(Math.max(1, coerceToInt(width)), Math.max(1, coerceToInt(height)), {
          depthBuffer: opts.depth !== false,
          samples: Math.max(0, coerceToInt(opts.samples))
        });
        // sRGB like the canvas, so readPixels gives the colors seen on screen and the texture
        // looks the same when it maps a material; "linear": true keeps the raw linear values.
        if (opts.linear !== true && THREE.SRGBColorSpace !== undefined) {
          target.texture.colorSpace = THREE.SRGBColorSpace;
        }
        target.__maldaRenderTarget = true;
        return target;
      }

      function requireTarget(target, apiName) {
        if (!target || !target.isWebGLRenderTarget) {
          throw new Error("mlRuntime.three." + apiName + " expects a render target from three.createRenderTarget.");
        }
        return target;
      }

      function setTargetSize(target, width, height) {
        requireTarget(target, "setTargetSize").setSize(Math.max(1, coerceToInt(width)), Math.max(1, coerceToInt(height)));
        return null;
      }

      // Draws into the target instead of the canvas; its texture can then map a material or feed a uniform.
      function renderToTarget(renderer, target, scene, camera, options) {
        const targetRenderer = renderer || ensureRenderer("renderToTarget");
        requireTarget(target, "renderToTarget");
        const previous = targetRenderer.getRenderTarget();
        targetRenderer.setRenderTarget(target);
        try {
          render(targetRenderer, scene, camera, options);
        } finally {
          targetRenderer.setRenderTarget(previous);
        }
        return null;
      }

      function getTargetTexture(target) {
        return requireTarget(target, "getTargetTexture").texture;
      }

      // RGBA bytes of a rectangle of the target (default all of it), rows from the top, as buf.bytes.
      function readPixels(renderer, target, x, y, width, height) {
        const targetRenderer = renderer || ensureRenderer("readPixels");
        requireTarget(target, "readPixels");
        const left = x === undefined || x === null ? 0 : coerceToInt(x);
        const top = y === undefined || y === null ? 0 : coerceToInt(y);
        const w = width === undefined || width === null ? target.width - left : coerceToInt(width);
        const h = height === undefined || height === null ? target.height - top : coerceToInt(height);
        if (left < 0 || top < 0 || w <= 0 || h <= 0 || left + w > target.width || top + h > target.height) {
          throw new Error("mlRuntime.three.readPixels rectangle " + left + "," + top + " " + w + "x" + h + " is outside the " + target.width + "x" + target.height + " target.");
        }
        const raw = new Uint8Array(w * h * 4);
        targetRenderer.readRenderTargetPixels(target, left, target.height - top - h, w, h, raw);
        // WebGL reads rows from the bottom; flip so row 0 is the top, like an image.
        const pixels = new Uint8Array(raw.length);
        const row = w * 4;
        for (let r = 0; r < h; r++) {
          pixels.set(raw.subarray((h - 1 - r) * row, (h - r) * row), r * row);
        }
        return pixels;
      }

      // Renders a frame and returns the canvas as a data URL ("image/png" by default, or "image/jpeg").
      function screenshot(renderer, scene, camera, type) {
        const targetRenderer = renderer || ensureRenderer("screenshot");
        render(targetRenderer, scene, camera);
        const canvas = targetRenderer.domElement;
        if (!canvas || typeof canvas.toDataURL !== "function") {
          throw new Error("mlRuntime.three.screenshot needs a renderer drawing to a canvas.");
        }
        return canvas.toDataURL(type === undefined || type === null ? "image/png" : coerceToString(type));
      }

      return {
        createRenderer,
        setClearColor,
        setRendererSize,
        setRenderScale,
        setAutoRenderScale,
        getRenderScale,
        getStats,
        showStats,
        createScene,
        createPerspectiveCamera,
        setCameraAspect,
        setPosition,
        setRotation,
        setScale,
        createBoxGeometry,
        createPlaneGeometry,
        createSphereGeometry,
        createCylinderGeometry,
        createTexture,
        createDataTexture,
        updateDataTexture,
        mandelbrotOrbit,
        createStandardMaterial,
        loadGLTF,
        modelIsReady,
        lookAt,
        createShaderMaterial,
        setUniform,
        createOrthographicCamera,
        createMesh,
        createInstancedMesh,
        setInstance,
        setInstanceCount,
        createGroup,
        createDirectionalLight,
        createAmbientLight,
        setShadows,
        setShadow,
        setLightShadow,
        setFog,
        setFogExp,
        add,
        render,
        start,
        startFixed,
        getFixedAlpha,
        stop,
        isKeyDown,
        wasKeyPressed,
        wasKeyReleased,
        getMouseX,
        getMouseY,
        isMouseDown,
        wasMousePressed,
        wasMouseReleased,
        createBufferGeometry,
        updateGeometry,
        getAttribute,
        setDrawRange,
        createLines,
        createPoints,
        pick,
        raycast,
        pickId,
        createOrbitControls,
        orbitControls,
        panControls,
        zoomControls,
        setControlsTarget,
        setControlsEnabled,
        controlsMoved,
        getControlsCamera,
        disposeControls,
        fitToBounds,
        setProjection,
        createRenderTarget,
        setTargetSize,
        renderToTarget,
        getTargetTexture,
        readPixels,
        screenshot,
        isGamepadConnected: (index) => state.gamepad.isConnected(index),
        getGamepadAxis: (index, axis, deadzone) => state.gamepad.getAxis(index, axis, deadzone),
        isGamepadButtonDown: (index, button) => state.gamepad.isButtonDown(index, button),
        wasGamepadButtonPressed: (index, button) => state.gamepad.wasButtonPressed(index, button),
        wasGamepadButtonReleased: (index, button) => state.gamepad.wasButtonReleased(index, button)
      };
    })(),
    // @malda-runtime-area-end three
    // @malda-runtime-area glsl
    // glsl.*: what an @shader() function needs to run on the host (the JavaScript twin the compiler
    // emits for a kernel that host code calls). A vec2 / vec3 / vec4 / ivec* / bvec* is a plain array
    // of 2 / 3 / 4 values, a float / int / bool a number or boolean. The emit is typed, so the
    // helpers trust their arguments: no coercion, no length checks. Same formulas as GLSL, in
    // float64: results agree with the GPU to float32 precision, not bit for bit.
    // A twin made with glsl.host("name", material) also reads that material: its uniforms as they
    // are now, and the backing array of a data texture for texelFetch.
    glsl: (() => {
      const isVector = Array.isArray;

      function lift1(f) {
        return (x) => {
          if (!isVector(x)) return f(x);
          const out = new Array(x.length);
          for (let i = 0; i < x.length; i++) out[i] = f(x[i]);
          return out;
        };
      }

      // Scalar broadcast: a scalar argument next to a vector applies to every component.
      function lift2(f) {
        return (a, b) => {
          const av = isVector(a);
          const bv = isVector(b);
          if (!av && !bv) return f(a, b);
          const n = av ? a.length : b.length;
          const out = new Array(n);
          for (let i = 0; i < n; i++) out[i] = f(av ? a[i] : a, bv ? b[i] : b);
          return out;
        };
      }

      function lift3(f) {
        return (a, b, c) => {
          const av = isVector(a);
          const bv = isVector(b);
          const cv = isVector(c);
          if (!av && !bv && !cv) return f(a, b, c);
          const n = av ? a.length : bv ? b.length : c.length;
          const out = new Array(n);
          for (let i = 0; i < n; i++) out[i] = f(av ? a[i] : a, bv ? b[i] : b, cv ? c[i] : c);
          return out;
        };
      }

      function toFloat(value) {
        return typeof value === "boolean" ? (value ? 1 : 0) : value;
      }

      // int(x) truncates toward zero, and | 0 keeps the 32-bit wrap of a GLSL int.
      function toInt(value) {
        return typeof value === "boolean" ? (value ? 1 : 0) : Math.trunc(value) | 0;
      }

      function toBool(value) {
        return typeof value === "boolean" ? value : value !== 0;
      }

      // vecN(...): one scalar fills every component; otherwise the arguments are read in order,
      // component by component, and what is left over of the last one is dropped (vec2(v3)).
      function construct(size, convert, args) {
        const out = new Array(size);
        if (args.length === 1 && !isVector(args[0])) {
          const value = convert(args[0]);
          for (let i = 0; i < size; i++) out[i] = value;
          return out;
        }
        let at = 0;
        for (let a = 0; a < args.length && at < size; a++) {
          const arg = args[a];
          if (isVector(arg)) {
            for (let i = 0; i < arg.length && at < size; i++) out[at++] = convert(arg[i]);
          } else {
            out[at++] = convert(arg);
          }
        }
        if (at < size) throw new Error(`glsl: a ${size}-component constructor got ${at} component(s).`);
        return out;
      }

      const scalar = (convert) => (value) => convert(isVector(value) ? value[0] : value);
      const vector = (size, convert) => (...args) => construct(size, convert, args);

      function dot(a, b) {
        if (!isVector(a)) return a * b;
        let sum = 0;
        for (let i = 0; i < a.length; i++) sum += a[i] * b[i];
        return sum;
      }

      function length(x) {
        return isVector(x) ? Math.sqrt(dot(x, x)) : Math.abs(x);
      }

      const add = lift2((a, b) => a + b);
      const sub = lift2((a, b) => a - b);
      const mul = lift2((a, b) => a * b);
      const div = lift2((a, b) => a / b);
      const clampScalar = (x, low, high) => Math.min(Math.max(x, low), high);

      function equal(a, b) {
        if (!isVector(a)) return a === b;
        for (let i = 0; i < a.length; i++) {
          if (a[i] !== b[i]) return false;
        }
        return true;
      }

      // ---- binding: a twin made with glsl.host reads its material ----

      function requireMaterial(material) {
        if (!material || typeof material !== "object" || !material.uniforms || typeof material.uniforms !== "object") {
          throw new Error("glsl.host expects a shader material created by three.createShaderMaterial.");
        }
        return material;
      }

      // A uniform as three.js holds it, as the host value a twin computes with: a Vector2-4 or a
      // Color is a list, a `uniform T name[N]` a list of those, a texture stays the texture.
      function hostValue(value) {
        if (value === null || typeof value !== "object") return value;
        if (isVector(value)) {
          const out = new Array(value.length);
          for (let i = 0; i < value.length; i++) out[i] = hostValue(value[i]);
          return out;
        }
        if (value.isColor) return [value.r, value.g, value.b];
        if (value.image !== undefined || value.isTexture) return value;
        if (typeof value.x === "number" && typeof value.y === "number") {
          if (typeof value.w === "number") return [value.x, value.y, value.z, value.w];
          if (typeof value.z === "number") return [value.x, value.y, value.z];
          return [value.x, value.y];
        }
        return value;
      }

      // The material's value now: three.setUniform and three.updateDataTexture are seen at the next
      // call, with nothing to rebind.
      function uniform(material, name) {
        const entry = requireMaterial(material).uniforms[name];
        if (!entry || typeof entry !== "object" || entry.value === undefined || entry.value === null) {
          throw new Error(`glsl.host: the material has no value for uniform '${name}'. Give it in the uniforms of three.createShaderMaterial or with three.setUniform.`);
        }
        return hostValue(entry.value);
      }

      // texelFetch on the backing array of a three.createDataTexture: RGBA, lod 0, no filtering.
      // A byte texture reads as the GPU normalizes it, 0..1.
      function texelFetch(sampler, coord, lod) {
        const texture = sampler && sampler.__maldaThreeTexture ? sampler.texture : sampler;
        const image = texture && texture.image;
        const data = image && image.data;
        if (!data || typeof data.length !== "number") {
          throw new Error("glsl.texelFetch on the host needs a data texture (three.createDataTexture): an image texture lives on the GPU.");
        }
        if (lod !== 0 && lod !== undefined) {
          throw new Error(`glsl.texelFetch on the host reads lod 0 only, not lod ${lod}.`);
        }
        const width = image.width;
        const height = image.height;
        const x = coord[0];
        const y = coord[1];
        if (!(x >= 0 && x < width && y >= 0 && y < height) || x !== Math.trunc(x) || y !== Math.trunc(y)) {
          throw new Error(`glsl.texelFetch: texel (${x}, ${y}) is outside the ${width}x${height} data texture.`);
        }
        const at = (y * width + x) * 4;
        if (at + 3 >= data.length) {
          throw new Error(`glsl.texelFetch: the ${width}x${height} data texture holds ${data.length} values, not 4 for each texel.`);
        }
        const scale = data instanceof Uint8Array || data instanceof Uint8ClampedArray ? 1 / 255 : 1;
        return [data[at] * scale, data[at + 1] * scale, data[at + 2] * scale, data[at + 3] * scale];
      }

      // glsl.host("name", material): the twin as a host function. A twin that reads uniforms takes
      // the material first; one that reads none is called as it is.
      function host(twin, material, bound) {
        requireMaterial(material);
        return bound ? (...args) => twin(material, ...args) : (...args) => twin(...args);
      }

      return {
        // ---- binding (glsl.host) ----
        host,
        material: requireMaterial,
        uniform,
        texelFetch,

        // ---- values: GLSL vectors are values, so a twin copies one where GLSL would ----
        copy: (value) => (isVector(value) ? value.slice() : value),
        // col = value for an `out` vector: the callee writes into its caller's list.
        assign(target, value) {
            for (let i = 0; i < target.length; i++) target[i] = value[i];
            return target;
        },
        float: scalar(toFloat),
        int: scalar(toInt),
        bool: scalar(toBool),
        vec2: vector(2, toFloat),
        vec3: vector(3, toFloat),
        vec4: vector(4, toFloat),
        ivec2: vector(2, toInt),
        ivec3: vector(3, toInt),
        ivec4: vector(4, toInt),
        bvec2: vector(2, toBool),
        bvec3: vector(3, toBool),
        bvec4: vector(4, toBool),

        // ---- operators with a vector operand (scalar code stays native in the emit) ----
        add,
        sub,
        mul,
        div,
        neg: lift1((x) => -x),
        // int and ivec* `/` and `%`: the quotient truncates toward zero.
        idiv: lift2((a, b) => Math.trunc(a / b) | 0),
        imod: lift2((a, b) => (a % b) | 0),
        eq: equal,
        ne: (a, b) => !equal(a, b),

        // ---- swizzles: component indexes 0..3 for x y z w (r g b a, s t p q) ----
        swizzle(value, indexes) {
          const out = new Array(indexes.length);
          for (let i = 0; i < indexes.length; i++) out[i] = value[indexes[i]];
          return out;
        },
        // v.xz = value: writes into `target` and returns it. A scalar goes to every named component
        // (the result of `v.xz *= 2.0` is computed by the emit, then stored here).
        setSwizzle(target, indexes, value) {
          if (isVector(value)) {
            // Read first: the source may be the target (v.xy = v.yx).
            const source = value.slice();
            for (let i = 0; i < indexes.length; i++) target[indexes[i]] = source[i];
          } else {
            for (let i = 0; i < indexes.length; i++) target[indexes[i]] = value;
          }
          return target;
        },

        // ---- built-ins, component-wise with scalar broadcast ----
        radians: lift1((x) => (x * Math.PI) / 180),
        degrees: lift1((x) => (x * 180) / Math.PI),
        sin: lift1(Math.sin),
        cos: lift1(Math.cos),
        tan: lift1(Math.tan),
        asin: lift1(Math.asin),
        acos: lift1(Math.acos),
        // atan(y_over_x) or atan(y, x).
        atan(y, x) {
          return x === undefined ? lift1(Math.atan)(y) : lift2(Math.atan2)(y, x);
        },
        sinh: lift1(Math.sinh),
        cosh: lift1(Math.cosh),
        tanh: lift1(Math.tanh),
        pow: lift2(Math.pow),
        exp: lift1(Math.exp),
        log: lift1(Math.log),
        exp2: lift1((x) => Math.pow(2, x)),
        log2: lift1(Math.log2),
        sqrt: lift1(Math.sqrt),
        inversesqrt: lift1((x) => 1 / Math.sqrt(x)),
        abs: lift1(Math.abs),
        sign: lift1(Math.sign),
        floor: lift1(Math.floor),
        ceil: lift1(Math.ceil),
        trunc: lift1(Math.trunc),
        // GLSL leaves the direction of a half open; this rounds it up, as Math.round does.
        round: lift1(Math.round),
        fract: lift1((x) => x - Math.floor(x)),
        // x - y * floor(x / y): the sign of y, unlike JavaScript's %.
        mod: lift2((x, y) => x - y * Math.floor(x / y)),
        min: lift2(Math.min),
        max: lift2(Math.max),
        clamp: lift3(clampScalar),
        mix: lift3((a, b, t) => a * (1 - t) + b * t),
        step: lift2((edge, x) => (x < edge ? 0 : 1)),
        smoothstep: lift3((edge0, edge1, x) => {
          const t = clampScalar((x - edge0) / (edge1 - edge0), 0, 1);
          return t * t * (3 - 2 * t);
        }),

        // ---- geometry ----
        length,
        distance: (a, b) => length(sub(a, b)),
        dot,
        cross: (a, b) => [
          a[1] * b[2] - a[2] * b[1],
          a[2] * b[0] - a[0] * b[2],
          a[0] * b[1] - a[1] * b[0]
        ],
        normalize: (x) => div(x, length(x)),
        faceforward: (n, i, nref) => (dot(nref, i) < 0 ? (isVector(n) ? n.slice() : n) : mul(n, -1)),
        reflect: (i, n) => sub(i, mul(n, 2 * dot(n, i))),
        refract(i, n, eta) {
          const d = dot(n, i);
          const k = 1 - eta * eta * (1 - d * d);
          if (k < 0) return isVector(i) ? new Array(i.length).fill(0) : 0;
          return sub(mul(i, eta), mul(n, eta * d + Math.sqrt(k)));
        },

        // ---- vector relations ----
        lessThan: lift2((a, b) => a < b),
        lessThanEqual: lift2((a, b) => a <= b),
        greaterThan: lift2((a, b) => a > b),
        greaterThanEqual: lift2((a, b) => a >= b),
        equal: lift2((a, b) => a === b),
        notEqual: lift2((a, b) => a !== b),
        any: (v) => v.some((x) => x),
        all: (v) => v.every((x) => x),
        not: (v) => v.map((x) => !x)
      };
    })()
    // @malda-runtime-area-end glsl
  };

  function nnLayerMatrix(rows, cols, scale) {
    const matrix = [];
    for (let i = 0; i < rows; i++) {
      const row = [];
      for (let j = 0; j < cols; j++) row.push(randomFloatBuiltin(-scale, scale));
      matrix.push(row);
    }
    return matrix;
  }

  function nnLayerZeros(rows, cols) {
    const matrix = [];
    for (let i = 0; i < rows; i++) {
      const row = [];
      for (let j = 0; j < cols; j++) row.push(0);
      matrix.push(row);
    }
    return matrix;
  }

  function neuralGemmRows(left, right, bias) {
    const rows = left.length;
    const inner = left[0].length;
    const cols = right[0].length;
    const packed = new Float64Array(inner * cols);
    for (let k = 0; k < inner; k++) {
      const row = right[k];
      const base = k * cols;
      for (let j = 0; j < cols; j++) packed[base + j] = row[j];
    }
    const acc = new Float64Array(cols);
    const out = [];
    for (let i = 0; i < rows; i++) {
      if (bias) {
        for (let j = 0; j < cols; j++) acc[j] = bias[j];
      } else {
        acc.fill(0);
      }
      const leftRow = left[i];
      for (let k = 0; k < inner; k++) {
        const value = leftRow[k];
        const base = k * cols;
        for (let j = 0; j < cols; j++) acc[j] += value * packed[base + j];
      }
      const row = [];
      for (let j = 0; j < cols; j++) row.push(acc[j]);
      out.push(row);
    }
    return out;
  }

  function nnLayerMatmul(left, right) {
    return neuralGemmRows(left, right, null);
  }

  function nnLayerTranspose(matrix) {
    const result = nnLayerZeros(matrix[0].length, matrix.length);
    for (let i = 0; i < matrix.length; i++) {
      for (let j = 0; j < matrix[i].length; j++) result[j][i] = matrix[i][j];
    }
    return result;
  }

  function nnReadMatrix(name, value, which) {
    if (!neuralIsMatrix(value)) throw new Error(name + "() " + which + " must be a numeric matrix");
    const width = value[0].length;
    const matrix = [];
    for (let r = 0; r < value.length; r++) {
      const row = neuralRequireVector(name, value[r], which);
      if (row.length !== width) throw new Error(name + "() " + which + " rows must have the same length");
      matrix.push(row);
    }
    return matrix;
  }

  function nnApplyOwnedVector(values, grad, learningRate) {
    for (let i = 0; i < values.length; i++) values[i] = values[i] - learningRate * grad[i];
  }

  function nnApplyOwnedMatrix(values, grad, learningRate) {
    for (let i = 0; i < values.length; i++) nnApplyOwnedVector(values[i], grad[i], learningRate);
  }

  function Conv(size, scale) {
    const argc = arguments.length;
    if (argc < 1 || argc > 2) throw new Error("Conv() expects 1 or 2 arguments: (size, scale?)");
    this.size = nnRequirePositiveInt("Conv", size, "size");
    let width = 1 / this.size;
    if (argc === 2) {
      width = nnRequireFinite("Conv", scale, "scale");
      if (width < 0) throw new Error("Conv() scale must be >= 0");
    }
    this.kernel = nnLayerMatrix(this.size, this.size, width);
    this._image = null;
    this._dKernel = null;
  }

  Conv.prototype.forward = function (image) {
    if (arguments.length !== 1) throw new Error("Conv.forward() expects 1 argument: (image)");
    const pixels = nnReadMatrix("Conv.forward", image, "image");
    if (pixels.length < this.size || pixels[0].length < this.size) {
      throw new Error("Conv.forward() image must be at least size x size");
    }
    const kernel = nnReadMatrix("Conv.forward", this.kernel, "kernel");
    const outRows = pixels.length - this.size + 1;
    const outCols = pixels[0].length - this.size + 1;
    const output = nnLayerZeros(outRows, outCols);
    for (let oy = 0; oy < outRows; oy++) {
      for (let ox = 0; ox < outCols; ox++) {
        let sum = 0;
        for (let ky = 0; ky < this.size; ky++) {
          for (let kx = 0; kx < this.size; kx++) sum += pixels[oy + ky][ox + kx] * kernel[ky][kx];
        }
        output[oy][ox] = sum;
      }
    }
    this._image = pixels;
    return output;
  };

  Conv.prototype.backward = function (upstream) {
    if (arguments.length !== 1) throw new Error("Conv.backward() expects 1 argument: (upstream)");
    if (this._image == null) throw new Error("Conv.backward() requires forward() first");
    const grad = nnReadMatrix("Conv.backward", upstream, "upstream");
    const outRows = this._image.length - this.size + 1;
    const outCols = this._image[0].length - this.size + 1;
    if (grad.length !== outRows || grad[0].length !== outCols) {
      throw new Error("Conv.backward() upstream must match the forward output");
    }
    const kernel = nnReadMatrix("Conv.backward", this.kernel, "kernel");
    const dKernel = nnLayerZeros(this.size, this.size);
    const dImage = nnLayerZeros(this._image.length, this._image[0].length);
    for (let oy = 0; oy < outRows; oy++) {
      for (let ox = 0; ox < outCols; ox++) {
        const dOut = grad[oy][ox];
        for (let ky = 0; ky < this.size; ky++) {
          for (let kx = 0; kx < this.size; kx++) {
            dKernel[ky][kx] += dOut * this._image[oy + ky][ox + kx];
            dImage[oy + ky][ox + kx] += dOut * kernel[ky][kx];
          }
        }
      }
    }
    this._dKernel = dKernel;
    return dImage;
  };

  Conv.prototype.sgd = function (learningRate) {
    if (arguments.length !== 1) throw new Error("Conv.sgd() expects 1 argument: (lr)");
    if (this._dKernel == null) throw new Error("Conv.sgd() requires backward() first");
    nnApplyOwnedMatrix(this.kernel, this._dKernel, nnRequireFinite("Conv.sgd", learningRate, "lr"));
    return null;
  };

  function Embedding(rows, dim, scale) {
    const argc = arguments.length;
    if (argc < 2 || argc > 3) throw new Error("Embedding() expects 2 or 3 arguments: (rows, dim, scale?)");
    this.rows = nnRequirePositiveInt("Embedding", rows, "rows");
    this.dim = nnRequirePositiveInt("Embedding", dim, "dim");
    let width = 1 / Math.sqrt(this.dim);
    if (argc === 3) {
      width = nnRequireFinite("Embedding", scale, "scale");
      if (width < 0) throw new Error("Embedding() scale must be >= 0");
    }
    this.table = nnLayerMatrix(this.rows, this.dim, width);
    this._index = -1;
    this._dRow = null;
  }

  Embedding.prototype.forward = function (index) {
    if (arguments.length !== 1) throw new Error("Embedding.forward() expects 1 argument: (index)");
    if (typeof index !== "number" || !Number.isInteger(index)) {
      throw new Error("Embedding.forward() index must be an integer");
    }
    if (index < 0 || index >= this.rows) throw new Error("Embedding.forward() index out of range");
    this._index = index;
    return this.table[index].slice();
  };

  Embedding.prototype.backward = function (upstream) {
    if (arguments.length !== 1) throw new Error("Embedding.backward() expects 1 argument: (upstream)");
    if (this._index < 0) throw new Error("Embedding.backward() requires forward() first");
    const grad = neuralRequireVector("Embedding.backward", upstream, "upstream");
    if (grad.length !== this.dim) throw new Error("Embedding.backward() upstream length must match dim");
    this._dRow = grad;
    return null;
  };

  Embedding.prototype.sgd = function (learningRate) {
    if (arguments.length !== 1) throw new Error("Embedding.sgd() expects 1 argument: (lr)");
    if (this._dRow == null || this._index < 0) throw new Error("Embedding.sgd() requires backward() first");
    nnApplyOwnedVector(this.table[this._index], this._dRow, nnRequireFinite("Embedding.sgd", learningRate, "lr"));
    return null;
  };

  function Rnn(inputSize, hiddenSize, activation, scale) {
    const argc = arguments.length;
    if (argc < 2 || argc > 4) {
      throw new Error("Rnn() expects 2 to 4 arguments: (inputSize, hiddenSize, activation?, scale?)");
    }
    this.inputSize = nnRequirePositiveInt("Rnn", inputSize, "inputSize");
    this.hiddenSize = nnRequirePositiveInt("Rnn", hiddenSize, "hiddenSize");
    this.activation = "tanh";
    if (argc >= 3) {
      if (typeof activation !== "string" || NN_DENSE_ACTIVATIONS.indexOf(activation) < 0) {
        throw new Error("Rnn() unknown activation '" + activation + "'");
      }
      this.activation = activation;
    }
    let width = 1 / Math.sqrt(this.inputSize);
    if (argc === 4) {
      width = nnRequireFinite("Rnn", scale, "scale");
      if (width < 0) throw new Error("Rnn() scale must be >= 0");
    }
    this.weightsXh = nnLayerMatrix(this.inputSize, this.hiddenSize, width);
    this.weightsHh = nnLayerMatrix(this.hiddenSize, this.hiddenSize, width);
    const bias = [];
    for (let j = 0; j < this.hiddenSize; j++) bias.push(randomFloatBuiltin(-width, width));
    this.bias = bias;
    this._steps = null;
    this._dXh = null;
    this._dHh = null;
    this._dBias = null;
  }

  Rnn.prototype.forward = function (sequence) {
    if (arguments.length !== 1 || !Array.isArray(sequence) || sequence.length === 0) {
      throw new Error("Rnn.forward() expects 1 argument: (sequence)");
    }
    const wxh = nnReadMatrix("Rnn.forward", this.weightsXh, "weightsXh");
    const whh = nnReadMatrix("Rnn.forward", this.weightsHh, "weightsHh");
    const bias = neuralRequireVector("Rnn.forward", this.bias, "bias");
    let hidden = [];
    for (let j = 0; j < this.hiddenSize; j++) hidden.push(0);
    const steps = [];
    const outputs = [];
    const act = this.activation === "linear" ? null : this.activation;
    for (let t = 0; t < sequence.length; t++) {
      const input = neuralRequireVector("Rnn.forward", sequence[t], "sequence");
      if (input.length !== this.inputSize) throw new Error("Rnn.forward() each input length must match inputSize");
      const pre = bias.slice();
      for (let j = 0; j < this.hiddenSize; j++) {
        for (let i = 0; i < this.inputSize; i++) pre[j] += input[i] * wxh[i][j];
        for (let i = 0; i < this.hiddenSize; i++) pre[j] += hidden[i] * whh[i][j];
      }
      const next = [];
      for (let j = 0; j < this.hiddenSize; j++) next.push(nnApplyActivation(act, pre[j]));
      steps.push({ input: input, hidden: hidden.slice(), pre: pre });
      hidden = next;
      outputs.push(next);
    }
    this._steps = steps;
    return outputs;
  };

  Rnn.prototype.backward = function (upstreams) {
    if (arguments.length !== 1 || !Array.isArray(upstreams)) {
      throw new Error("Rnn.backward() expects 1 argument: (upstreams)");
    }
    if (this._steps == null) throw new Error("Rnn.backward() requires forward() first");
    if (upstreams.length !== this._steps.length) {
      throw new Error("Rnn.backward() upstreams must have one vector per step");
    }
    const wxh = nnReadMatrix("Rnn.backward", this.weightsXh, "weightsXh");
    const whh = nnReadMatrix("Rnn.backward", this.weightsHh, "weightsHh");
    const dXh = nnLayerZeros(this.inputSize, this.hiddenSize);
    const dHh = nnLayerZeros(this.hiddenSize, this.hiddenSize);
    const dBias = [];
    for (let j = 0; j < this.hiddenSize; j++) dBias.push(0);
    const dInputs = [];
    let dhNext = [];
    for (let j = 0; j < this.hiddenSize; j++) dhNext.push(0);
    const act = this.activation === "linear" ? null : this.activation;
    for (let t = this._steps.length - 1; t >= 0; t--) {
      const upstream = neuralRequireVector("Rnn.backward", upstreams[t], "upstreams");
      if (upstream.length !== this.hiddenSize) {
        throw new Error("Rnn.backward() each upstream length must match hiddenSize");
      }
      const step = this._steps[t];
      const dPre = [];
      for (let j = 0; j < this.hiddenSize; j++) {
        dPre.push((upstream[j] + dhNext[j]) * nnApplyDerivative(act, step.pre[j]));
      }
      for (let i = 0; i < this.inputSize; i++) {
        for (let j = 0; j < this.hiddenSize; j++) dXh[i][j] += step.input[i] * dPre[j];
      }
      for (let i = 0; i < this.hiddenSize; i++) {
        for (let j = 0; j < this.hiddenSize; j++) dHh[i][j] += step.hidden[i] * dPre[j];
      }
      for (let j = 0; j < this.hiddenSize; j++) dBias[j] += dPre[j];
      const dInput = [];
      for (let i = 0; i < this.inputSize; i++) {
        let sum = 0;
        for (let j = 0; j < this.hiddenSize; j++) sum += dPre[j] * wxh[i][j];
        dInput.push(sum);
      }
      dInputs[t] = dInput;
      dhNext = [];
      for (let i = 0; i < this.hiddenSize; i++) {
        let sum = 0;
        for (let j = 0; j < this.hiddenSize; j++) sum += dPre[j] * whh[i][j];
        dhNext.push(sum);
      }
    }
    this._dXh = dXh;
    this._dHh = dHh;
    this._dBias = dBias;
    return dInputs;
  };

  Rnn.prototype.sgd = function (learningRate) {
    if (arguments.length !== 1) throw new Error("Rnn.sgd() expects 1 argument: (lr)");
    if (this._dXh == null || this._dHh == null || this._dBias == null) {
      throw new Error("Rnn.sgd() requires backward() first");
    }
    const step = nnRequireFinite("Rnn.sgd", learningRate, "lr");
    nnApplyOwnedMatrix(this.weightsXh, this._dXh, step);
    nnApplyOwnedMatrix(this.weightsHh, this._dHh, step);
    nnApplyOwnedVector(this.bias, this._dBias, step);
    return null;
  };

  function LayerNorm(features) {
    if (arguments.length !== 1) throw new Error("LayerNorm() expects 1 argument: (features)");
    this.features = nnRequirePositiveInt("LayerNorm", features, "features");
    this.gamma = [];
    this.beta = [];
    for (let i = 0; i < this.features; i++) {
      this.gamma.push(1);
      this.beta.push(0);
    }
    this._xhat = null;
    this._rstd = 0;
    this._dGamma = null;
    this._dBeta = null;
  }

  LayerNorm.prototype.forward = function (x) {
    if (arguments.length !== 1) throw new Error("LayerNorm.forward() expects 1 argument: (x)");
    const input = neuralRequireVector("LayerNorm.forward", x, "x");
    if (input.length !== this.features) throw new Error("LayerNorm.forward() length must match features");
    let mean = 0;
    for (let i = 0; i < input.length; i++) mean += input[i];
    mean /= input.length;
    let variance = 0;
    for (let i = 0; i < input.length; i++) {
      const delta = input[i] - mean;
      variance += delta * delta;
    }
    variance /= input.length;
    this._rstd = 1 / Math.sqrt(variance + 0.00001);
    this._xhat = [];
    const output = [];
    for (let i = 0; i < input.length; i++) {
      const hat = (input[i] - mean) * this._rstd;
      this._xhat.push(hat);
      output.push(this.gamma[i] * hat + this.beta[i]);
    }
    return output;
  };

  LayerNorm.prototype.backward = function (upstream) {
    if (arguments.length !== 1) throw new Error("LayerNorm.backward() expects 1 argument: (upstream)");
    if (this._xhat == null) throw new Error("LayerNorm.backward() requires forward() first");
    const grad = neuralRequireVector("LayerNorm.backward", upstream, "upstream");
    if (grad.length !== this.features) throw new Error("LayerNorm.backward() upstream length must match features");
    const dGamma = [];
    const dBeta = [];
    const dxhat = [];
    for (let i = 0; i < this.features; i++) {
      dBeta.push(grad[i]);
      dGamma.push(grad[i] * this._xhat[i]);
      dxhat.push(grad[i] * this.gamma[i]);
    }
    let meanDx = 0;
    let meanDxX = 0;
    for (let i = 0; i < this.features; i++) {
      meanDx += dxhat[i];
      meanDxX += dxhat[i] * this._xhat[i];
    }
    meanDx /= this.features;
    meanDxX /= this.features;
    const dInput = [];
    for (let i = 0; i < this.features; i++) {
      dInput.push(this._rstd * (dxhat[i] - meanDx - this._xhat[i] * meanDxX));
    }
    this._dGamma = dGamma;
    this._dBeta = dBeta;
    return dInput;
  };

  LayerNorm.prototype.sgd = function (learningRate) {
    if (arguments.length !== 1) throw new Error("LayerNorm.sgd() expects 1 argument: (lr)");
    if (this._dGamma == null || this._dBeta == null) throw new Error("LayerNorm.sgd() requires backward() first");
    const step = nnRequireFinite("LayerNorm.sgd", learningRate, "lr");
    nnApplyOwnedVector(this.gamma, this._dGamma, step);
    nnApplyOwnedVector(this.beta, this._dBeta, step);
    return null;
  };

  function Attention(length, dim, scale) {
    const argc = arguments.length;
    if (argc < 2 || argc > 3) throw new Error("Attention() expects 2 or 3 arguments: (length, dim, scale?)");
    this.length = nnRequirePositiveInt("Attention", length, "length");
    this.dim = nnRequirePositiveInt("Attention", dim, "dim");
    this.scale = argc === 3 ? nnRequireFinite("Attention", scale, "scale") : 1 / Math.sqrt(this.dim);
    const width = 1 / Math.sqrt(this.dim);
    this.query = nnLayerMatrix(this.length, this.dim, width);
    this.key = nnLayerMatrix(this.length, this.dim, width);
    this._value = null;
    this._probs = null;
    this._blocked = null;
    this._dQuery = null;
    this._dKey = null;
  }

  Object.defineProperty(Attention.prototype, "probs", {
    get: function () {
      if (this._probs == null) throw new Error("Attention.probs requires forward() first");
      return this._probs.map(function (row) { return row.slice(); });
    }
  });

  Attention.prototype.forward = function (value, mask) {
    const argc = arguments.length;
    if (argc < 1 || argc > 2) throw new Error("Attention.forward() expects 1 or 2 arguments: (value, mask?)");
    const tokens = nnReadMatrix("Attention.forward", value, "value");
    if (tokens.length !== this.length || tokens[0].length !== this.dim) {
      throw new Error("Attention.forward() value must be length x dim");
    }
    let maskMatrix = null;
    if (argc === 2) {
      maskMatrix = nnReadMatrix("Attention.forward", mask, "mask");
      if (maskMatrix.length !== this.length || maskMatrix[0].length !== this.length) {
        throw new Error("Attention.forward() mask must be length x length");
      }
    }
    const query = nnReadMatrix("Attention.forward", this.query, "query");
    const key = nnReadMatrix("Attention.forward", this.key, "key");
    const scores = nnLayerMatmul(query, nnLayerTranspose(key));
    const probs = [];
    const blocked = [];
    for (let i = 0; i < this.length; i++) {
      const row = [];
      blocked[i] = [];
      for (let j = 0; j < this.length; j++) {
        blocked[i][j] = maskMatrix != null && maskMatrix[i][j] < 0.5;
        row.push(blocked[i][j] ? -1.0e9 : scores[i][j] * this.scale);
      }
      probs.push(nnSoftmax(row));
    }
    this._value = tokens;
    this._probs = probs;
    this._blocked = blocked;
    return nnLayerMatmul(probs, tokens);
  };

  Attention.prototype.backward = function (upstream) {
    if (arguments.length !== 1) throw new Error("Attention.backward() expects 1 argument: (upstream)");
    if (this._value == null || this._probs == null) throw new Error("Attention.backward() requires forward() first");
    const grad = nnReadMatrix("Attention.backward", upstream, "upstream");
    if (grad.length !== this.length || grad[0].length !== this.dim) {
      throw new Error("Attention.backward() upstream must be length x dim");
    }
    const dProbs = nnLayerMatmul(grad, nnLayerTranspose(this._value));
    const dScores = nnLayerZeros(this.length, this.length);
    for (let i = 0; i < this.length; i++) {
      let dot = 0;
      for (let j = 0; j < this.length; j++) dot += dProbs[i][j] * this._probs[i][j];
      for (let j = 0; j < this.length; j++) {
        const local = this._probs[i][j] * (dProbs[i][j] - dot);
        dScores[i][j] = this._blocked[i][j] ? 0 : local * this.scale;
      }
    }
    const query = nnReadMatrix("Attention.backward", this.query, "query");
    const key = nnReadMatrix("Attention.backward", this.key, "key");
    this._dQuery = nnLayerMatmul(dScores, key);
    this._dKey = nnLayerMatmul(nnLayerTranspose(dScores), query);
    return nnLayerMatmul(nnLayerTranspose(this._probs), grad);
  };

  Attention.prototype.sgd = function (learningRate) {
    if (arguments.length !== 1) throw new Error("Attention.sgd() expects 1 argument: (lr)");
    if (this._dQuery == null || this._dKey == null) throw new Error("Attention.sgd() requires backward() first");
    const step = nnRequireFinite("Attention.sgd", learningRate, "lr");
    nnApplyOwnedMatrix(this.query, this._dQuery, step);
    nnApplyOwnedMatrix(this.key, this._dKey, step);
    return null;
  };

  function SelfAttention(dim, scale) {
    const argc = arguments.length;
    if (argc < 1 || argc > 2) throw new Error("SelfAttention() expects 1 or 2 arguments: (dim, scale?)");
    this.dim = nnRequirePositiveInt("SelfAttention", dim, "dim");
    this.scale = argc === 2 ? nnRequireFinite("SelfAttention", scale, "scale") : 1 / Math.sqrt(this.dim);
    const width = 1 / Math.sqrt(this.dim);
    this.wq = nnLayerMatrix(this.dim, this.dim, width);
    this.wk = nnLayerMatrix(this.dim, this.dim, width);
    this.wv = nnLayerMatrix(this.dim, this.dim, width);
    this._x = null;
    this._q = null;
    this._k = null;
    this._v = null;
    this._probs = null;
    this._blocked = null;
    this._dWq = null;
    this._dWk = null;
    this._dWv = null;
  }

  function nnReadSquare(name, value, which, dim) {
    const matrix = nnReadMatrix(name, value, which);
    if (matrix.length !== dim || matrix[0].length !== dim) {
      throw new Error(name + "() " + which + " must be dim x dim");
    }
    return matrix;
  }

  function nnAddMatrix(left, right) {
    const out = [];
    for (let i = 0; i < left.length; i++) {
      const row = [];
      for (let j = 0; j < left[i].length; j++) row.push(left[i][j] + right[i][j]);
      out.push(row);
    }
    return out;
  }

  Object.defineProperty(SelfAttention.prototype, "probs", {
    get: function () {
      if (this._probs == null) throw new Error("SelfAttention.probs requires forward() first");
      return this._probs.map(function (row) { return row.slice(); });
    }
  });

  SelfAttention.prototype.forward = function (value, mask) {
    const argc = arguments.length;
    if (argc < 1 || argc > 2) throw new Error("SelfAttention.forward() expects 1 or 2 arguments: (x, mask?)");
    const tokens = nnReadMatrix("SelfAttention.forward", value, "x");
    if (tokens[0].length !== this.dim) throw new Error("SelfAttention.forward() rows must have length dim");
    let maskMatrix = null;
    if (argc === 2) {
      maskMatrix = nnReadMatrix("SelfAttention.forward", mask, "mask");
      if (maskMatrix.length !== tokens.length || maskMatrix[0].length !== tokens.length) {
        throw new Error("SelfAttention.forward() mask must be sequence x sequence");
      }
    }
    const wq = nnReadSquare("SelfAttention.forward", this.wq, "wq", this.dim);
    const wk = nnReadSquare("SelfAttention.forward", this.wk, "wk", this.dim);
    const wv = nnReadSquare("SelfAttention.forward", this.wv, "wv", this.dim);
    const query = nnLayerMatmul(tokens, wq);
    const key = nnLayerMatmul(tokens, wk);
    const projected = nnLayerMatmul(tokens, wv);
    const scores = nnLayerMatmul(query, nnLayerTranspose(key));
    const probs = [];
    const blocked = [];
    for (let i = 0; i < tokens.length; i++) {
      const row = [];
      blocked[i] = [];
      for (let j = 0; j < tokens.length; j++) {
        blocked[i][j] = maskMatrix != null && maskMatrix[i][j] < 0.5;
        row.push(blocked[i][j] ? -1.0e9 : scores[i][j] * this.scale);
      }
      probs.push(nnSoftmax(row));
    }
    this._x = tokens;
    this._q = query;
    this._k = key;
    this._v = projected;
    this._probs = probs;
    this._blocked = blocked;
    return nnLayerMatmul(probs, projected);
  };

  SelfAttention.prototype.backward = function (upstream) {
    if (arguments.length !== 1) throw new Error("SelfAttention.backward() expects 1 argument: (upstream)");
    if (this._x == null || this._q == null || this._k == null || this._v == null || this._probs == null) {
      throw new Error("SelfAttention.backward() requires forward() first");
    }
    const grad = nnReadMatrix("SelfAttention.backward", upstream, "upstream");
    if (grad.length !== this._x.length || grad[0].length !== this.dim) {
      throw new Error("SelfAttention.backward() upstream must match the forward output");
    }
    const dValue = nnLayerMatmul(nnLayerTranspose(this._probs), grad);
    const dProbs = nnLayerMatmul(grad, nnLayerTranspose(this._v));
    const dScores = nnLayerZeros(this._x.length, this._x.length);
    for (let i = 0; i < this._x.length; i++) {
      let dot = 0;
      for (let j = 0; j < this._x.length; j++) dot += dProbs[i][j] * this._probs[i][j];
      for (let j = 0; j < this._x.length; j++) {
        const local = this._probs[i][j] * (dProbs[i][j] - dot);
        dScores[i][j] = this._blocked[i][j] ? 0 : local * this.scale;
      }
    }
    const dQuery = nnLayerMatmul(dScores, this._k);
    const dKey = nnLayerMatmul(nnLayerTranspose(dScores), this._q);
    this._dWq = nnLayerMatmul(nnLayerTranspose(this._x), dQuery);
    this._dWk = nnLayerMatmul(nnLayerTranspose(this._x), dKey);
    this._dWv = nnLayerMatmul(nnLayerTranspose(this._x), dValue);
    const wq = nnReadSquare("SelfAttention.backward", this.wq, "wq", this.dim);
    const wk = nnReadSquare("SelfAttention.backward", this.wk, "wk", this.dim);
    const wv = nnReadSquare("SelfAttention.backward", this.wv, "wv", this.dim);
    return nnAddMatrix(
      nnAddMatrix(nnLayerMatmul(dQuery, nnLayerTranspose(wq)), nnLayerMatmul(dKey, nnLayerTranspose(wk))),
      nnLayerMatmul(dValue, nnLayerTranspose(wv)));
  };

  SelfAttention.prototype.sgd = function (learningRate) {
    if (arguments.length !== 1) throw new Error("SelfAttention.sgd() expects 1 argument: (lr)");
    if (this._dWq == null || this._dWk == null || this._dWv == null) {
      throw new Error("SelfAttention.sgd() requires backward() first");
    }
    const step = nnRequireFinite("SelfAttention.sgd", learningRate, "lr");
    nnApplyOwnedMatrix(this.wq, this._dWq, step);
    nnApplyOwnedMatrix(this.wk, this._dWk, step);
    nnApplyOwnedMatrix(this.wv, this._dWv, step);
    return null;
  };

  function nnVolumeError(name) {
    throw new Error(name + " tensor must be channels×height×width or batch×channels×height×width");
  }

  function nnReadVolume(name, value) {
    if (!Array.isArray(value) || value.length === 0) nnVolumeError(name);
    if (!Array.isArray(value[0]) || value[0].length === 0 || !Array.isArray(value[0][0]) || value[0][0].length === 0) {
      nnVolumeError(name);
    }
    const batched = Array.isArray(value[0][0][0]);
    const nchw = batched ? value : [value];
    const channels = nchw[0].length;
    const height = nchw[0][0].length;
    const width = Array.isArray(nchw[0][0][0]) ? nchw[0][0][0].length : 0;
    if (channels === 0 || height === 0 || width === 0) nnVolumeError(name);
    const data = [];
    for (let b = 0; b < nchw.length; b++) {
      if (!Array.isArray(nchw[b]) || nchw[b].length !== channels) {
        throw new Error(name + " tensor channels must match");
      }
      const sample = [];
      for (let c = 0; c < channels; c++) {
        if (!Array.isArray(nchw[b][c]) || nchw[b][c].length !== height) {
          throw new Error(name + " tensor rows must match");
        }
        const plane = [];
        for (let h = 0; h < height; h++) {
          if (!Array.isArray(nchw[b][c][h]) || nchw[b][c][h].length !== width) {
            throw new Error(name + " tensor columns must match");
          }
          const row = [];
          for (let w = 0; w < width; w++) {
            const cell = nchw[b][c][h][w];
            if (typeof cell !== "number" || !Number.isFinite(cell)) {
              throw new Error(name + " tensor must be numeric");
            }
            row.push(cell);
          }
          plane.push(row);
        }
        sample.push(plane);
      }
      data.push(sample);
    }
    return { data: data, batched: batched, batch: data.length, channels: channels, height: height, width: width };
  }

  function nnWriteVolume(volume, batched) {
    return batched ? volume : volume[0];
  }

  function nnZeros4(batch, channels, height, width) {
    const data = [];
    for (let b = 0; b < batch; b++) {
      const sample = [];
      for (let c = 0; c < channels; c++) {
        const plane = [];
        for (let h = 0; h < height; h++) {
          const row = [];
          for (let w = 0; w < width; w++) row.push(0);
          plane.push(row);
        }
        sample.push(plane);
      }
      data.push(sample);
    }
    return data;
  }

  function nnConvGeometry(padding, inH, inW, kernel, stride) {
    if (padding === "same") {
      const outH = Math.floor((inH + stride - 1) / stride);
      const outW = Math.floor((inW + stride - 1) / stride);
      const totalH = Math.max(0, (outH - 1) * stride + kernel - inH);
      const totalW = Math.max(0, (outW - 1) * stride + kernel - inW);
      return { outH: outH, outW: outW, padTop: Math.floor(totalH / 2), padLeft: Math.floor(totalW / 2) };
    }
    return {
      outH: Math.floor((inH - kernel) / stride) + 1,
      outW: Math.floor((inW - kernel) / stride) + 1,
      padTop: 0,
      padLeft: 0
    };
  }

  function nnPoolOut(length, pool, stride) {
    return Math.floor((length - pool) / stride) + 1;
  }

  function nnActivateScalar(name, x) {
    if (name === "linear") return x;
    if (name === "relu") return x > 0 ? x : 0;
    if (name === "leakyRelu") return x > 0 ? x : 0.01 * x;
    if (name === "elu") return x > 0 ? x : Math.exp(x) - 1;
    if (name === "gelu") return nnGeluScalar(x);
    if (name === "silu") return x * mathSigmoidScalar(x);
    if (name === "softplus") return nnSoftplusScalar(x);
    if (name === "sigmoid") return mathSigmoidScalar(x);
    if (name === "tanh") return Math.tanh(x);
    throw new Error("Activation() unknown activation '" + name + "'");
  }

  function nnActivateDerivScalar(name, x) {
    if (name === "linear") return 1;
    if (name === "relu") return x > 0 ? 1 : 0;
    if (name === "leakyRelu") return x > 0 ? 1 : 0.01;
    if (name === "elu") return x > 0 ? 1 : Math.exp(x);
    if (name === "gelu") return nnDGeluScalar(x);
    if (name === "silu") return nnDSiluScalar(x);
    if (name === "softplus") return mathSigmoidScalar(x);
    if (name === "sigmoid") {
      const s = mathSigmoidScalar(x);
      return s * (1 - s);
    }
    if (name === "tanh") {
      const t = Math.tanh(x);
      return 1 - t * t;
    }
    throw new Error("Activation() unknown activation '" + name + "'");
  }

  function nnMapDeep(value, fn, name) {
    if (Array.isArray(value)) {
      const out = [];
      for (let i = 0; i < value.length; i++) out.push(nnMapDeep(value[i], fn, name));
      return out;
    }
    if (typeof value !== "number" || !Number.isFinite(value)) {
      throw new Error(name + " tensor must be numeric");
    }
    return fn(value);
  }

  function nnZipMul(left, right, name) {
    const leftArr = Array.isArray(left);
    const rightArr = Array.isArray(right);
    if (leftArr || rightArr) {
      if (!leftArr || !rightArr || left.length !== right.length) {
        throw new Error(name + " upstream shape must match the forward input");
      }
      const out = [];
      for (let i = 0; i < left.length; i++) out.push(nnZipMul(left[i], right[i], name));
      return out;
    }
    if (typeof left !== "number" || typeof right !== "number") {
      throw new Error(name + " upstream shape must match the forward input");
    }
    return left * right;
  }

  function nnReadChannels(name, value) {
    if (!Array.isArray(value) || value.length === 0) {
      throw new Error(name + " upstream must be an array");
    }
    if (Array.isArray(value[0])) {
      const channels = value[0].length;
      const rows = [];
      for (let b = 0; b < value.length; b++) {
        const row = neuralRequireVector(name, value[b], "upstream");
        if (row.length !== channels) throw new Error(name + " upstream rows must have the same length");
        rows.push(row);
      }
      return rows;
    }
    return [neuralRequireVector(name, value, "upstream")];
  }

  function nnWriteChannels(rows, batched) {
    if (!batched) return rows[0].slice();
    const out = [];
    for (let b = 0; b < rows.length; b++) out.push(rows[b].slice());
    return out;
  }

  function Conv2D(inChannels, outChannels, kernelSize, stride, padding, scale) {
    const argc = arguments.length;
    if (argc < 3 || argc > 6) {
      throw new Error("Conv2D() expects 3 to 6 arguments: (inChannels, outChannels, kernelSize, stride?, padding?, scale?)");
    }
    this.inChannels = nnRequirePositiveInt("Conv2D", inChannels, "inChannels");
    this.outChannels = nnRequirePositiveInt("Conv2D", outChannels, "outChannels");
    this.kernelSize = nnRequirePositiveInt("Conv2D", kernelSize, "kernelSize");
    this.stride = argc >= 4 ? nnRequirePositiveInt("Conv2D", stride, "stride") : 1;
    this.padding = "valid";
    if (argc >= 5) {
      if (typeof padding !== "string" || (padding !== "valid" && padding !== "same")) {
        throw new Error("Conv2D() padding must be \"valid\" or \"same\"");
      }
      this.padding = padding;
    }
    let width = 1 / Math.sqrt(this.inChannels * this.kernelSize * this.kernelSize);
    if (argc === 6) {
      width = nnRequireFinite("Conv2D", scale, "scale");
      if (width < 0) throw new Error("Conv2D() scale must be >= 0");
    }
    this.weights = [];
    for (let ic = 0; ic < this.inChannels; ic++) {
      const outs = [];
      for (let oc = 0; oc < this.outChannels; oc++) outs.push(nnLayerMatrix(this.kernelSize, this.kernelSize, width));
      this.weights.push(outs);
    }
    const bias = [];
    for (let oc = 0; oc < this.outChannels; oc++) bias.push(randomFloatBuiltin(-width, width));
    this.bias = bias;
    this._input = null;
    this._inputBatched = false;
    this._dWeights = null;
    this._dBias = null;
  }

  Conv2D.prototype.forward = function (input) {
    if (arguments.length !== 1) throw new Error("Conv2D.forward() expects 1 argument: (input)");
    const volume = nnReadVolume("Conv2D.forward", input);
    if (volume.channels !== this.inChannels) {
      throw new Error("Conv2D.forward() expected " + this.inChannels + " input channels, got " + volume.channels);
    }
    const geo = nnConvGeometry(this.padding, volume.height, volume.width, this.kernelSize, this.stride);
    if (geo.outH < 1 || geo.outW < 1) throw new Error("Conv2D.forward() input is smaller than the kernel");
    const output = nnZeros4(volume.batch, this.outChannels, geo.outH, geo.outW);
    for (let b = 0; b < volume.batch; b++) {
      for (let oc = 0; oc < this.outChannels; oc++) {
        for (let oh = 0; oh < geo.outH; oh++) {
          for (let ow = 0; ow < geo.outW; ow++) {
            let sum = this.bias[oc];
            const ihStart = oh * this.stride - geo.padTop;
            const iwStart = ow * this.stride - geo.padLeft;
            for (let ic = 0; ic < this.inChannels; ic++) {
              for (let kh = 0; kh < this.kernelSize; kh++) {
                for (let kw = 0; kw < this.kernelSize; kw++) {
                  const ih = ihStart + kh;
                  const iw = iwStart + kw;
                  if (ih >= 0 && ih < volume.height && iw >= 0 && iw < volume.width) {
                    sum += volume.data[b][ic][ih][iw] * this.weights[ic][oc][kh][kw];
                  }
                }
              }
            }
            output[b][oc][oh][ow] = sum;
          }
        }
      }
    }
    this._input = volume.data;
    this._inputBatched = volume.batched;
    this._inH = volume.height;
    this._inW = volume.width;
    return nnWriteVolume(output, volume.batched);
  };

  Conv2D.prototype.backward = function (upstream) {
    if (arguments.length !== 1) throw new Error("Conv2D.backward() expects 1 argument: (upstream)");
    if (this._input == null) throw new Error("Conv2D.backward() requires forward() first");
    const grad = nnReadVolume("Conv2D.backward", upstream);
    const geo = nnConvGeometry(this.padding, this._inH, this._inW, this.kernelSize, this.stride);
    if (grad.batch !== this._input.length || grad.channels !== this.outChannels || grad.height !== geo.outH || grad.width !== geo.outW) {
      throw new Error("Conv2D.backward() upstream must match the forward output");
    }
    const dInput = nnZeros4(grad.batch, this.inChannels, this._inH, this._inW);
    const dWeights = nnZeros4(this.inChannels, this.outChannels, this.kernelSize, this.kernelSize);
    const dBias = [];
    for (let oc = 0; oc < this.outChannels; oc++) dBias.push(0);
    for (let b = 0; b < grad.batch; b++) {
      for (let oc = 0; oc < this.outChannels; oc++) {
        for (let oh = 0; oh < geo.outH; oh++) {
          for (let ow = 0; ow < geo.outW; ow++) {
            const g = grad.data[b][oc][oh][ow];
            dBias[oc] += g;
            const ihStart = oh * this.stride - geo.padTop;
            const iwStart = ow * this.stride - geo.padLeft;
            for (let ic = 0; ic < this.inChannels; ic++) {
              for (let kh = 0; kh < this.kernelSize; kh++) {
                for (let kw = 0; kw < this.kernelSize; kw++) {
                  const ih = ihStart + kh;
                  const iw = iwStart + kw;
                  if (ih >= 0 && ih < this._inH && iw >= 0 && iw < this._inW) {
                    dWeights[ic][oc][kh][kw] += g * this._input[b][ic][ih][iw];
                    dInput[b][ic][ih][iw] += g * this.weights[ic][oc][kh][kw];
                  }
                }
              }
            }
          }
        }
      }
    }
    this._dWeights = dWeights;
    this._dBias = dBias;
    return nnWriteVolume(dInput, this._inputBatched);
  };

  Conv2D.prototype.sgd = function (learningRate) {
    if (arguments.length !== 1) throw new Error("Conv2D.sgd() expects 1 argument: (lr)");
    if (this._dWeights == null || this._dBias == null) throw new Error("Conv2D.sgd() requires backward() first");
    const step = nnRequireFinite("Conv2D.sgd", learningRate, "lr");
    for (let ic = 0; ic < this.inChannels; ic++) {
      for (let oc = 0; oc < this.outChannels; oc++) {
        nnApplyOwnedMatrix(this.weights[ic][oc], this._dWeights[ic][oc], step);
      }
    }
    nnApplyOwnedVector(this.bias, this._dBias, step);
    return null;
  };

  function MaxPool2D(poolSize, stride) {
    const argc = arguments.length;
    if (argc < 1 || argc > 2) throw new Error("MaxPool2D() expects 1 or 2 arguments: (poolSize, stride?)");
    this.poolSize = nnRequirePositiveInt("MaxPool2D", poolSize, "poolSize");
    this.stride = argc === 2 ? nnRequirePositiveInt("MaxPool2D", stride, "stride") : this.poolSize;
    this._indices = null;
  }

  MaxPool2D.prototype.forward = function (input) {
    if (arguments.length !== 1) throw new Error("MaxPool2D.forward() expects 1 argument: (input)");
    const volume = nnReadVolume("MaxPool2D.forward", input);
    const outH = nnPoolOut(volume.height, this.poolSize, this.stride);
    const outW = nnPoolOut(volume.width, this.poolSize, this.stride);
    if (outH < 1 || outW < 1) throw new Error("MaxPool2D.forward() input is smaller than the pool");
    const output = nnZeros4(volume.batch, volume.channels, outH, outW);
    const indices = nnZeros4(volume.batch, volume.channels, outH, outW);
    for (let b = 0; b < volume.batch; b++) {
      for (let c = 0; c < volume.channels; c++) {
        for (let oh = 0; oh < outH; oh++) {
          for (let ow = 0; ow < outW; ow++) {
            let maxVal = -Infinity;
            let maxIdx = 0;
            const ihStart = oh * this.stride;
            const iwStart = ow * this.stride;
            for (let ph = 0; ph < this.poolSize; ph++) {
              for (let pw = 0; pw < this.poolSize; pw++) {
                const val = volume.data[b][c][ihStart + ph][iwStart + pw];
                if (val > maxVal) {
                  maxVal = val;
                  maxIdx = ph * this.poolSize + pw;
                }
              }
            }
            output[b][c][oh][ow] = maxVal;
            indices[b][c][oh][ow] = maxIdx;
          }
        }
      }
    }
    this._indices = indices;
    this._batch = volume.batch;
    this._channels = volume.channels;
    this._inH = volume.height;
    this._inW = volume.width;
    this._batched = volume.batched;
    return nnWriteVolume(output, volume.batched);
  };

  MaxPool2D.prototype.backward = function (upstream) {
    if (arguments.length !== 1) throw new Error("MaxPool2D.backward() expects 1 argument: (upstream)");
    if (this._indices == null) throw new Error("MaxPool2D.backward() requires forward() first");
    const grad = nnReadVolume("MaxPool2D.backward", upstream);
    const outH = nnPoolOut(this._inH, this.poolSize, this.stride);
    const outW = nnPoolOut(this._inW, this.poolSize, this.stride);
    if (grad.batch !== this._batch || grad.channels !== this._channels || grad.height !== outH || grad.width !== outW) {
      throw new Error("MaxPool2D.backward() upstream must match the forward output");
    }
    const dInput = nnZeros4(this._batch, this._channels, this._inH, this._inW);
    for (let b = 0; b < this._batch; b++) {
      for (let c = 0; c < this._channels; c++) {
        for (let oh = 0; oh < outH; oh++) {
          for (let ow = 0; ow < outW; ow++) {
            const maxIdx = this._indices[b][c][oh][ow];
            const ph = Math.floor(maxIdx / this.poolSize);
            const pw = maxIdx % this.poolSize;
            dInput[b][c][oh * this.stride + ph][ow * this.stride + pw] += grad.data[b][c][oh][ow];
          }
        }
      }
    }
    return nnWriteVolume(dInput, this._batched);
  };

  function AvgPool2D(poolSize, stride) {
    const argc = arguments.length;
    if (argc < 1 || argc > 2) throw new Error("AvgPool2D() expects 1 or 2 arguments: (poolSize, stride?)");
    this.poolSize = nnRequirePositiveInt("AvgPool2D", poolSize, "poolSize");
    this.stride = argc === 2 ? nnRequirePositiveInt("AvgPool2D", stride, "stride") : this.poolSize;
    this._seen = false;
  }

  AvgPool2D.prototype.forward = function (input) {
    if (arguments.length !== 1) throw new Error("AvgPool2D.forward() expects 1 argument: (input)");
    const volume = nnReadVolume("AvgPool2D.forward", input);
    const outH = nnPoolOut(volume.height, this.poolSize, this.stride);
    const outW = nnPoolOut(volume.width, this.poolSize, this.stride);
    if (outH < 1 || outW < 1) throw new Error("AvgPool2D.forward() input is smaller than the pool");
    const output = nnZeros4(volume.batch, volume.channels, outH, outW);
    const area = this.poolSize * this.poolSize;
    for (let b = 0; b < volume.batch; b++) {
      for (let c = 0; c < volume.channels; c++) {
        for (let oh = 0; oh < outH; oh++) {
          for (let ow = 0; ow < outW; ow++) {
            let sum = 0;
            const ihStart = oh * this.stride;
            const iwStart = ow * this.stride;
            for (let ph = 0; ph < this.poolSize; ph++) {
              for (let pw = 0; pw < this.poolSize; pw++) sum += volume.data[b][c][ihStart + ph][iwStart + pw];
            }
            output[b][c][oh][ow] = sum / area;
          }
        }
      }
    }
    this._batch = volume.batch;
    this._channels = volume.channels;
    this._inH = volume.height;
    this._inW = volume.width;
    this._batched = volume.batched;
    this._seen = true;
    return nnWriteVolume(output, volume.batched);
  };

  AvgPool2D.prototype.backward = function (upstream) {
    if (arguments.length !== 1) throw new Error("AvgPool2D.backward() expects 1 argument: (upstream)");
    if (!this._seen) throw new Error("AvgPool2D.backward() requires forward() first");
    const grad = nnReadVolume("AvgPool2D.backward", upstream);
    const outH = nnPoolOut(this._inH, this.poolSize, this.stride);
    const outW = nnPoolOut(this._inW, this.poolSize, this.stride);
    if (grad.batch !== this._batch || grad.channels !== this._channels || grad.height !== outH || grad.width !== outW) {
      throw new Error("AvgPool2D.backward() upstream must match the forward output");
    }
    const dInput = nnZeros4(this._batch, this._channels, this._inH, this._inW);
    const area = this.poolSize * this.poolSize;
    for (let b = 0; b < this._batch; b++) {
      for (let c = 0; c < this._channels; c++) {
        for (let oh = 0; oh < outH; oh++) {
          for (let ow = 0; ow < outW; ow++) {
            const g = grad.data[b][c][oh][ow] / area;
            const ihStart = oh * this.stride;
            const iwStart = ow * this.stride;
            for (let ph = 0; ph < this.poolSize; ph++) {
              for (let pw = 0; pw < this.poolSize; pw++) dInput[b][c][ihStart + ph][iwStart + pw] += g;
            }
          }
        }
      }
    }
    return nnWriteVolume(dInput, this._batched);
  };

  function nnCollect(value, into, name) {
    if (Array.isArray(value)) {
      for (let i = 0; i < value.length; i++) nnCollect(value[i], into, name);
      return;
    }
    if (typeof value !== "number" || !Number.isFinite(value)) throw new Error(name + " input must be numeric");
    into.push(value);
  }

  function nnScatter(values, template, index, name) {
    if (!Array.isArray(template)) {
      if (index.i >= values.length) throw new Error(name + " upstream length must match the forward output");
      return values[index.i++];
    }
    const copy = [];
    for (let i = 0; i < template.length; i++) copy.push(nnScatter(values, template[i], index, name));
    return copy;
  }

  function nnIsRank4(value) {
    return Array.isArray(value) && value.length > 0 && Array.isArray(value[0]) &&
      value[0].length > 0 && Array.isArray(value[0][0]) &&
      value[0][0].length > 0 && Array.isArray(value[0][0][0]);
  }

  function nnFlattenOne(value) {
    const flat = [];
    nnCollect(value, flat, "Flatten.forward()");
    if (flat.length === 0) throw new Error("Flatten.forward() input must contain a number");
    return flat;
  }

  function nnScatterOne(upstream, template) {
    const grad = neuralRequireVector("Flatten.backward", upstream, "upstream");
    const index = { i: 0 };
    const restored = nnScatter(grad, template, index, "Flatten.backward()");
    if (index.i !== grad.length) throw new Error("Flatten.backward() upstream length must match the forward output");
    return restored;
  }

  function Flatten() {
    if (arguments.length !== 0) throw new Error("Flatten() expects no arguments");
    this._template = null;
    this._batched = false;
  }

  Flatten.prototype.forward = function (input) {
    if (arguments.length !== 1) throw new Error("Flatten.forward() expects 1 argument: (input)");
    this._template = nnMapDeep(input, function (n) { return n; }, "Flatten.forward()");
    if (nnIsRank4(input)) {
      this._batched = true;
      const rows = [];
      for (let b = 0; b < input.length; b++) rows.push(nnFlattenOne(input[b]));
      return rows;
    }
    this._batched = false;
    return nnFlattenOne(input);
  };

  Flatten.prototype.backward = function (upstream) {
    if (arguments.length !== 1) throw new Error("Flatten.backward() expects 1 argument: (upstream)");
    if (this._template == null) throw new Error("Flatten.backward() requires forward() first");
    if (this._batched) {
      if (!neuralIsMatrix(upstream) || upstream.length !== this._template.length) {
        throw new Error("Flatten.backward() upstream length must match the forward output");
      }
      const restored = [];
      for (let b = 0; b < this._template.length; b++) restored.push(nnScatterOne(upstream[b], this._template[b]));
      return restored;
    }
    return nnScatterOne(upstream, this._template);
  };

  function BatchNorm2D(numFeatures, momentum, eps) {
    const argc = arguments.length;
    if (argc < 1 || argc > 3) {
      throw new Error("BatchNorm2D() expects 1 to 3 arguments: (numFeatures, momentum?, eps?)");
    }
    this.numFeatures = nnRequirePositiveInt("BatchNorm2D", numFeatures, "numFeatures");
    this._momentum = argc >= 2 ? nnRequireFinite("BatchNorm2D", momentum, "momentum") : 0.1;
    this._eps = argc === 3 ? nnRequireFinite("BatchNorm2D", eps, "eps") : 0.00001;
    this.gamma = [];
    this.beta = [];
    this.runningMean = [];
    this.runningVar = [];
    for (let i = 0; i < this.numFeatures; i++) {
      this.gamma.push(1);
      this.beta.push(0);
      this.runningMean.push(0);
      this.runningVar.push(1);
    }
    this.training = true;
    this._normalized = null;
    this._std = null;
    this._dGamma = null;
    this._dBeta = null;
  }

  BatchNorm2D.prototype.train = function () {
    if (arguments.length !== 0) throw new Error("BatchNorm2D.train() expects no arguments");
    this.training = true;
    return null;
  };

  BatchNorm2D.prototype.eval = function () {
    if (arguments.length !== 0) throw new Error("BatchNorm2D.eval() expects no arguments");
    this.training = false;
    return null;
  };

  BatchNorm2D.prototype.forward = function (input) {
    if (arguments.length !== 1) throw new Error("BatchNorm2D.forward() expects 1 argument: (input)");
    const volume = nnReadVolume("BatchNorm2D.forward", input);
    if (volume.channels !== this.numFeatures) {
      throw new Error("BatchNorm2D.forward() expected " + this.numFeatures + " channels, got " + volume.channels);
    }
    const output = nnZeros4(volume.batch, volume.channels, volume.height, volume.width);
    this._batched = volume.batched;
    if (this.training) {
      const spatial = volume.batch * volume.height * volume.width;
      const mean = [];
      const variance = [];
      for (let c = 0; c < volume.channels; c++) {
        let sum = 0;
        for (let b = 0; b < volume.batch; b++) {
          for (let h = 0; h < volume.height; h++) {
            for (let w = 0; w < volume.width; w++) sum += volume.data[b][c][h][w];
          }
        }
        mean.push(sum / spatial);
        variance.push(0);
      }
      for (let c = 0; c < volume.channels; c++) {
        let acc = 0;
        for (let b = 0; b < volume.batch; b++) {
          for (let h = 0; h < volume.height; h++) {
            for (let w = 0; w < volume.width; w++) {
              const diff = volume.data[b][c][h][w] - mean[c];
              acc += diff * diff;
            }
          }
        }
        variance[c] = acc / spatial;
        this.runningMean[c] = (1 - this._momentum) * this.runningMean[c] + this._momentum * mean[c];
        this.runningVar[c] = (1 - this._momentum) * this.runningVar[c] + this._momentum * variance[c];
      }
      this._std = [];
      this._normalized = nnZeros4(volume.batch, volume.channels, volume.height, volume.width);
      for (let c = 0; c < volume.channels; c++) {
        this._std.push(Math.sqrt(variance[c] + this._eps));
        for (let b = 0; b < volume.batch; b++) {
          for (let h = 0; h < volume.height; h++) {
            for (let w = 0; w < volume.width; w++) {
              this._normalized[b][c][h][w] = (volume.data[b][c][h][w] - mean[c]) / this._std[c];
              output[b][c][h][w] = this.gamma[c] * this._normalized[b][c][h][w] + this.beta[c];
            }
          }
        }
      }
    } else {
      for (let c = 0; c < volume.channels; c++) {
        const std = Math.sqrt(this.runningVar[c] + this._eps);
        for (let b = 0; b < volume.batch; b++) {
          for (let h = 0; h < volume.height; h++) {
            for (let w = 0; w < volume.width; w++) {
              output[b][c][h][w] = this.gamma[c] * ((volume.data[b][c][h][w] - this.runningMean[c]) / std) + this.beta[c];
            }
          }
        }
      }
      this._normalized = null;
      this._std = null;
    }
    return nnWriteVolume(output, volume.batched);
  };

  BatchNorm2D.prototype.backward = function (upstream) {
    if (arguments.length !== 1) throw new Error("BatchNorm2D.backward() expects 1 argument: (upstream)");
    if (this._normalized == null || this._std == null) {
      throw new Error("BatchNorm2D.backward() requires forward() first in training mode");
    }
    const grad = nnReadVolume("BatchNorm2D.backward", upstream);
    const batch = this._normalized.length;
    const channels = this._normalized[0].length;
    const height = this._normalized[0][0].length;
    const width = this._normalized[0][0][0].length;
    if (grad.batch !== batch || grad.channels !== channels || grad.height !== height || grad.width !== width) {
      throw new Error("BatchNorm2D.backward() upstream must match the forward output");
    }
    const dGamma = [];
    const dBeta = [];
    const dInput = nnZeros4(batch, channels, height, width);
    const spatial = batch * height * width;
    for (let c = 0; c < channels; c++) {
      let meanDnorm = 0;
      let meanDnormNorm = 0;
      dGamma.push(0);
      dBeta.push(0);
      for (let b = 0; b < batch; b++) {
        for (let h = 0; h < height; h++) {
          for (let w = 0; w < width; w++) {
            const g = grad.data[b][c][h][w];
            dBeta[c] += g;
            dGamma[c] += g * this._normalized[b][c][h][w];
            const dnorm = g * this.gamma[c];
            meanDnorm += dnorm;
            meanDnormNorm += dnorm * this._normalized[b][c][h][w];
          }
        }
      }
      meanDnorm /= spatial;
      meanDnormNorm /= spatial;
      for (let b = 0; b < batch; b++) {
        for (let h = 0; h < height; h++) {
          for (let w = 0; w < width; w++) {
            const dnorm = grad.data[b][c][h][w] * this.gamma[c];
            dInput[b][c][h][w] = (dnorm - meanDnorm - this._normalized[b][c][h][w] * meanDnormNorm) / this._std[c];
          }
        }
      }
    }
    this._dGamma = dGamma;
    this._dBeta = dBeta;
    return nnWriteVolume(dInput, this._batched);
  };

  BatchNorm2D.prototype.sgd = function (learningRate) {
    if (arguments.length !== 1) throw new Error("BatchNorm2D.sgd() expects 1 argument: (lr)");
    if (this._dGamma == null || this._dBeta == null) throw new Error("BatchNorm2D.sgd() requires backward() first");
    const step = nnRequireFinite("BatchNorm2D.sgd", learningRate, "lr");
    nnApplyOwnedVector(this.gamma, this._dGamma, step);
    nnApplyOwnedVector(this.beta, this._dBeta, step);
    return null;
  };

  function Dropout2D(p) {
    if (arguments.length !== 1) throw new Error("Dropout2D() expects 1 argument: (p)");
    this.p = nnRequireFinite("Dropout2D", p, "p");
    if (this.p < 0 || this.p >= 1) throw new Error("Dropout2D() p must be in [0, 1)");
    this.training = true;
    this._mask = null;
    this._seen = false;
    this._batched = false;
  }

  Dropout2D.prototype.train = function () {
    if (arguments.length !== 0) throw new Error("Dropout2D.train() expects no arguments");
    this.training = true;
    return null;
  };

  Dropout2D.prototype.eval = function () {
    if (arguments.length !== 0) throw new Error("Dropout2D.eval() expects no arguments");
    this.training = false;
    return null;
  };

  Dropout2D.prototype.forward = function (input) {
    if (arguments.length !== 1) throw new Error("Dropout2D.forward() expects 1 argument: (input)");
    const volume = nnReadVolume("Dropout2D.forward", input);
    const output = nnZeros4(volume.batch, volume.channels, volume.height, volume.width);
    this._batched = volume.batched;
    this._seen = true;
    if (this.training && this.p > 0) {
      this._mask = nnZeros4(volume.batch, volume.channels, volume.height, volume.width);
      const scale = 1 / (1 - this.p);
      for (let b = 0; b < volume.batch; b++) {
        for (let c = 0; c < volume.channels; c++) {
          for (let h = 0; h < volume.height; h++) {
            for (let w = 0; w < volume.width; w++) {
              const keep = randomFloatBuiltin(0, 1) >= this.p;
              this._mask[b][c][h][w] = keep ? 1 : 0;
              output[b][c][h][w] = keep ? volume.data[b][c][h][w] * scale : 0;
            }
          }
        }
      }
    } else {
      this._mask = null;
      for (let b = 0; b < volume.batch; b++) {
        for (let c = 0; c < volume.channels; c++) {
          for (let h = 0; h < volume.height; h++) {
            for (let w = 0; w < volume.width; w++) output[b][c][h][w] = volume.data[b][c][h][w];
          }
        }
      }
    }
    return nnWriteVolume(output, volume.batched);
  };

  Dropout2D.prototype.backward = function (upstream) {
    if (arguments.length !== 1) throw new Error("Dropout2D.backward() expects 1 argument: (upstream)");
    if (!this._seen) throw new Error("Dropout2D.backward() requires forward() first");
    const grad = nnReadVolume("Dropout2D.backward", upstream);
    const dInput = nnZeros4(grad.batch, grad.channels, grad.height, grad.width);
    if (this._mask != null) {
      if (this._mask.length !== grad.batch || this._mask[0].length !== grad.channels
          || this._mask[0][0].length !== grad.height || this._mask[0][0][0].length !== grad.width) {
        throw new Error("Dropout2D.backward() upstream must match the forward output");
      }
      const scale = 1 / (1 - this.p);
      for (let b = 0; b < grad.batch; b++) {
        for (let c = 0; c < grad.channels; c++) {
          for (let h = 0; h < grad.height; h++) {
            for (let w = 0; w < grad.width; w++) {
              dInput[b][c][h][w] = this._mask[b][c][h][w] ? grad.data[b][c][h][w] * scale : 0;
            }
          }
        }
      }
    } else {
      for (let b = 0; b < grad.batch; b++) {
        for (let c = 0; c < grad.channels; c++) {
          for (let h = 0; h < grad.height; h++) {
            for (let w = 0; w < grad.width; w++) dInput[b][c][h][w] = grad.data[b][c][h][w];
          }
        }
      }
    }
    return nnWriteVolume(dInput, this._batched);
  };

  function nnFlattenNumbers(name, value) {
    if (!Array.isArray(value)) throw new Error(name + " input must be an array");
    const flat = [];
    function walk(node) {
      if (Array.isArray(node)) {
        for (let i = 0; i < node.length; i++) walk(node[i]);
        return;
      }
      if (typeof node !== "number" || !Number.isFinite(node)) throw new Error(name + " tensor must be numeric");
      flat.push(node);
    }
    walk(value);
    if (flat.length === 0) throw new Error(name + " tensor must contain a number");
    return flat;
  }

  function nnProjectNumbers(values, template) {
    let index = 0;
    function scatter(node) {
      if (Array.isArray(node)) {
        const out = [];
        for (let i = 0; i < node.length; i++) out.push(scatter(node[i]));
        return out;
      }
      const number = values[index];
      index++;
      return number;
    }
    return scatter(template);
  }

  function Dropout(p) {
    if (arguments.length !== 1) throw new Error("Dropout() expects 1 argument: (p)");
    this.p = nnRequireFinite("Dropout", p, "p");
    if (this.p < 0 || this.p >= 1) throw new Error("Dropout() p must be in [0, 1)");
    this.training = true;
    this._factors = null;
    this._seen = false;
  }

  Dropout.prototype.train = function () {
    if (arguments.length !== 0) throw new Error("Dropout.train() expects no arguments");
    this.training = true;
    return null;
  };

  Dropout.prototype.eval = function () {
    if (arguments.length !== 0) throw new Error("Dropout.eval() expects no arguments");
    this.training = false;
    return null;
  };

  Dropout.prototype.forward = function (input) {
    if (arguments.length !== 1) throw new Error("Dropout.forward() expects 1 argument: (input)");
    if (!Array.isArray(input)) throw new Error("Dropout.forward() input must be an array");
    const flat = nnFlattenNumbers("Dropout.forward", input);
    const factors = [];
    const output = [];
    if (this.training && this.p > 0) {
      const scale = 1 / (1 - this.p);
      for (let i = 0; i < flat.length; i++) {
        const keep = randomFloatBuiltin(0, 1) >= this.p;
        factors.push(keep ? scale : 0);
        output.push(keep ? flat[i] * scale : 0);
      }
    } else {
      for (let i = 0; i < flat.length; i++) {
        factors.push(1);
        output.push(flat[i]);
      }
    }
    this._factors = nnProjectNumbers(factors, input);
    this._seen = true;
    return nnProjectNumbers(output, input);
  };

  Dropout.prototype.backward = function (upstream) {
    if (arguments.length !== 1) throw new Error("Dropout.backward() expects 1 argument: (upstream)");
    if (!this._seen || this._factors == null) throw new Error("Dropout.backward() requires forward() first");
    return nnZipMul(upstream, this._factors, "Dropout.backward");
  };

  function GlobalAvgPool2D() {
    if (arguments.length !== 0) throw new Error("GlobalAvgPool2D() expects no arguments");
    this._seen = false;
  }

  GlobalAvgPool2D.prototype.forward = function (input) {
    if (arguments.length !== 1) throw new Error("GlobalAvgPool2D.forward() expects 1 argument: (input)");
    const volume = nnReadVolume("GlobalAvgPool2D.forward", input);
    const rows = [];
    const spatial = volume.height * volume.width;
    for (let b = 0; b < volume.batch; b++) {
      const row = [];
      for (let c = 0; c < volume.channels; c++) {
        let sum = 0;
        for (let h = 0; h < volume.height; h++) {
          for (let w = 0; w < volume.width; w++) sum += volume.data[b][c][h][w];
        }
        row.push(sum / spatial);
      }
      rows.push(row);
    }
    this._batch = volume.batch;
    this._channels = volume.channels;
    this._height = volume.height;
    this._width = volume.width;
    this._batched = volume.batched;
    this._seen = true;
    return nnWriteChannels(rows, volume.batched);
  };

  GlobalAvgPool2D.prototype.backward = function (upstream) {
    if (arguments.length !== 1) throw new Error("GlobalAvgPool2D.backward() expects 1 argument: (upstream)");
    if (!this._seen) throw new Error("GlobalAvgPool2D.backward() requires forward() first");
    const rows = nnReadChannels("GlobalAvgPool2D.backward", upstream);
    if (rows.length !== this._batch || rows[0].length !== this._channels) {
      throw new Error("GlobalAvgPool2D.backward() upstream must match the forward output");
    }
    const dInput = nnZeros4(this._batch, this._channels, this._height, this._width);
    const scale = 1 / (this._height * this._width);
    for (let b = 0; b < this._batch; b++) {
      for (let c = 0; c < this._channels; c++) {
        const value = rows[b][c] * scale;
        for (let h = 0; h < this._height; h++) {
          for (let w = 0; w < this._width; w++) dInput[b][c][h][w] = value;
        }
      }
    }
    return nnWriteVolume(dInput, this._batched);
  };

  function GlobalMaxPool2D() {
    if (arguments.length !== 0) throw new Error("GlobalMaxPool2D() expects no arguments");
    this._indices = null;
  }

  GlobalMaxPool2D.prototype.forward = function (input) {
    if (arguments.length !== 1) throw new Error("GlobalMaxPool2D.forward() expects 1 argument: (input)");
    const volume = nnReadVolume("GlobalMaxPool2D.forward", input);
    const rows = [];
    const indices = [];
    for (let b = 0; b < volume.batch; b++) {
      const row = [];
      const idx = [];
      for (let c = 0; c < volume.channels; c++) {
        let maxVal = -Infinity;
        let maxIdx = 0;
        for (let h = 0; h < volume.height; h++) {
          for (let w = 0; w < volume.width; w++) {
            const val = volume.data[b][c][h][w];
            if (val > maxVal) {
              maxVal = val;
              maxIdx = h * volume.width + w;
            }
          }
        }
        row.push(maxVal);
        idx.push(maxIdx);
      }
      rows.push(row);
      indices.push(idx);
    }
    this._batch = volume.batch;
    this._channels = volume.channels;
    this._height = volume.height;
    this._width = volume.width;
    this._batched = volume.batched;
    this._indices = indices;
    return nnWriteChannels(rows, volume.batched);
  };

  GlobalMaxPool2D.prototype.backward = function (upstream) {
    if (arguments.length !== 1) throw new Error("GlobalMaxPool2D.backward() expects 1 argument: (upstream)");
    if (this._indices == null) throw new Error("GlobalMaxPool2D.backward() requires forward() first");
    const rows = nnReadChannels("GlobalMaxPool2D.backward", upstream);
    if (rows.length !== this._batch || rows[0].length !== this._channels) {
      throw new Error("GlobalMaxPool2D.backward() upstream must match the forward output");
    }
    const dInput = nnZeros4(this._batch, this._channels, this._height, this._width);
    for (let b = 0; b < this._batch; b++) {
      for (let c = 0; c < this._channels; c++) {
        const idx = this._indices[b][c];
        dInput[b][c][Math.floor(idx / this._width)][idx % this._width] = rows[b][c];
      }
    }
    return nnWriteVolume(dInput, this._batched);
  };

  function Activation(name) {
    if (arguments.length !== 1) throw new Error("Activation() expects 1 argument: (name)");
    if (typeof name !== "string" || NN_DENSE_ACTIVATIONS.indexOf(name) < 0) {
      throw new Error("Activation() unknown activation '" + name + "'");
    }
    this.activation = name;
    this._pre = null;
  }

  Activation.prototype.forward = function (x) {
    if (arguments.length !== 1) throw new Error("Activation.forward() expects 1 argument: (x)");
    this._pre = nnMapDeep(x, function (n) { return n; }, "Activation.forward()");
    const self = this;
    return nnMapDeep(this._pre, function (n) { return nnActivateScalar(self.activation, n); }, "Activation.forward()");
  };

  Activation.prototype.backward = function (upstream) {
    if (arguments.length !== 1) throw new Error("Activation.backward() expects 1 argument: (upstream)");
    if (this._pre == null) throw new Error("Activation.backward() requires forward() first");
    const self = this;
    const deriv = nnMapDeep(this._pre, function (n) { return nnActivateDerivScalar(self.activation, n); }, "Activation.backward()");
    return nnZipMul(upstream, deriv, "Activation.backward()");
  };

  // state() / load(state): type, named parameter tensors, and layers / branches for containers.
  // load checks the whole state before it writes, then copies into the live parameter arrays.
  const NN_STATE_TYPES = [
    ["Dense", Dense, ["weights", "bias"]],
    ["Sequential", Sequential, []],
    ["Parallel", Parallel, []],
    ["Identity", Identity, []],
    ["Conv", Conv, ["kernel"]],
    ["Embedding", Embedding, ["table"]],
    ["Rnn", Rnn, ["weightsXh", "weightsHh", "bias"]],
    ["LayerNorm", LayerNorm, ["gamma", "beta"]],
    ["Attention", Attention, ["query", "key"]],
    ["SelfAttention", SelfAttention, ["wq", "wk", "wv"]],
    ["Conv2D", Conv2D, ["weights", "bias"]],
    ["MaxPool2D", MaxPool2D, []],
    ["AvgPool2D", AvgPool2D, []],
    ["Flatten", Flatten, []],
    ["BatchNorm2D", BatchNorm2D, ["gamma", "beta", "runningMean", "runningVar"]],
    ["Dropout", Dropout, []],
    ["Dropout2D", Dropout2D, []],
    ["GlobalAvgPool2D", GlobalAvgPool2D, []],
    ["GlobalMaxPool2D", GlobalMaxPool2D, []],
    ["Activation", Activation, []]
  ];

  function nnStateEntry(layer, verb) {
    for (let i = 0; i < NN_STATE_TYPES.length; i++) {
      if (layer instanceof NN_STATE_TYPES[i][1]) return NN_STATE_TYPES[i];
    }
    const name = layer && layer.constructor && layer.constructor.name ? layer.constructor.name : "object";
    throw new Error((verb || "state") + "() unsupported layer type: " + name);
  }

  function nnStateChildren(layer) {
    if (layer instanceof Sequential) return { key: "layers", items: layer.layers };
    if (layer instanceof Parallel) return { key: "branches", items: layer.branches };
    return null;
  }

  function nnStateOf(layer) {
    const entry = nnStateEntry(layer);
    const state = markDict({ type: entry[0] });
    for (let i = 0; i < entry[2].length; i++) state[entry[2][i]] = nnCloneDeep(layer[entry[2][i]]);
    const children = nnStateChildren(layer);
    if (children) state[children.key] = children.items.map(nnStateOf);
    return state;
  }

  // grads() mirrors state() for the tensors stored by the last backward.
  // BatchNorm running statistics are buffers, not gradients. An embedding
  // table is zeros except the row selected by the last forward.
  const NN_GRAD_FIELDS = {
    Dense: [["weights", "_dWeights"], ["bias", "_dBias"]],
    Conv: [["kernel", "_dKernel"]],
    Rnn: [["weightsXh", "_dXh"], ["weightsHh", "_dHh"], ["bias", "_dBias"]],
    LayerNorm: [["gamma", "_dGamma"], ["beta", "_dBeta"]],
    Attention: [["query", "_dQuery"], ["key", "_dKey"]],
    SelfAttention: [["wq", "_dWq"], ["wk", "_dWk"], ["wv", "_dWv"]],
    Conv2D: [["weights", "_dWeights"], ["bias", "_dBias"]],
    BatchNorm2D: [["gamma", "_dGamma"], ["beta", "_dBeta"]]
  };

  function nnEmbeddingGradient(layer) {
    if (layer._dRow == null || layer._index < 0) return null;
    const table = [];
    for (let row = 0; row < layer.table.length; row++) {
      const values = [];
      for (let col = 0; col < layer.table[row].length; col++) {
        values.push(row === layer._index ? layer._dRow[col] : 0);
      }
      table.push(values);
    }
    return table;
  }

  function nnGradsOf(layer) {
    const entry = nnStateEntry(layer, "grads");
    const grads = markDict({ type: entry[0] });
    if (entry[0] === "Embedding") {
      const table = nnEmbeddingGradient(layer);
      if (table == null) throw new Error("Embedding.grads() requires backward() first");
      grads.table = table;
    } else {
      const fields = NN_GRAD_FIELDS[entry[0]];
      if (fields) {
        for (let i = 0; i < fields.length; i++) {
          const value = layer[fields[i][1]];
          if (value == null) throw new Error(entry[0] + ".grads() requires backward() first");
          grads[fields[i][0]] = nnCloneDeep(value);
        }
      }
    }
    const children = nnStateChildren(layer);
    if (children) grads[children.key] = children.items.map(nnGradsOf);
    return grads;
  }

  function nnStateCopy(owner, live, saved, path, write) {
    if (!Array.isArray(saved) || saved.length !== live.length) {
      throw new Error(owner + ".load() " + path + " must have " + live.length + " entries");
    }
    for (let i = 0; i < live.length; i++) {
      if (Array.isArray(live[i])) {
        nnStateCopy(owner, live[i], saved[i], path + "[" + i + "]", write);
        continue;
      }
      if (typeof saved[i] !== "number") throw new Error(owner + ".load() " + path + "[" + i + "] must be a number");
      if (!Number.isFinite(saved[i])) throw new Error(owner + ".load() " + path + "[" + i + "] must be finite");
      if (write) live[i] = saved[i];
    }
  }

  function nnStateApply(owner, layer, state, path, write) {
    const entry = nnStateEntry(layer);
    if (state == null || typeof state !== "object" || Array.isArray(state)) {
      throw new Error(owner + ".load() " + path + " must be an object");
    }
    if (typeof state.type !== "string") throw new Error(owner + ".load() " + path + ".type must be a string");
    if (state.type !== entry[0]) {
      throw new Error(owner + ".load() " + path + " is a " + state.type + " state, expected " + entry[0]);
    }
    for (let i = 0; i < entry[2].length; i++) {
      const name = entry[2][i];
      if (!Object.prototype.hasOwnProperty.call(state, name)) {
        throw new Error(owner + ".load() " + path + "." + name + " is missing");
      }
      nnStateCopy(owner, layer[name], state[name], path + "." + name, write);
    }
    const children = nnStateChildren(layer);
    if (!children) return;
    const rows = state[children.key];
    if (!Array.isArray(rows)) throw new Error(owner + ".load() " + path + "." + children.key + " must be an array");
    if (rows.length !== children.items.length) {
      throw new Error(owner + ".load() " + path + "." + children.key + " has " + rows.length
        + " entries, expected " + children.items.length);
    }
    for (let i = 0; i < rows.length; i++) {
      nnStateApply(owner, children.items[i], rows[i], path + "." + children.key + "[" + i + "]", write);
    }
  }

  NN_STATE_TYPES.forEach(function (entry) {
    entry[1].prototype.state = function () {
      if (arguments.length !== 0) throw new Error(entry[0] + ".state() expects no arguments");
      return nnStateOf(this);
    };
    entry[1].prototype.grads = function () {
      if (arguments.length !== 0) throw new Error(entry[0] + ".grads() expects no arguments");
      return nnGradsOf(this);
    };
    entry[1].prototype.load = function (state) {
      if (arguments.length !== 1) throw new Error(entry[0] + ".load() expects 1 argument: (state)");
      nnStateApply(entry[0], this, state, "state", false);
      nnStateApply(entry[0], this, state, "state", true);
      return null;
    };
  });

  global.Dense = Dense;
  global.Sequential = Sequential;
  global.Parallel = Parallel;
  global.Identity = Identity;
  global.Conv = Conv;
  global.Conv2D = Conv2D;
  global.MaxPool2D = MaxPool2D;
  global.AvgPool2D = AvgPool2D;
  global.Flatten = Flatten;
  global.BatchNorm2D = BatchNorm2D;
  global.Dropout = Dropout;
  global.Dropout2D = Dropout2D;
  global.GlobalAvgPool2D = GlobalAvgPool2D;
  global.GlobalMaxPool2D = GlobalMaxPool2D;
  global.Activation = Activation;
  global.Embedding = Embedding;
  global.Rnn = Rnn;
  global.LayerNorm = LayerNorm;
  global.Attention = Attention;
  global.SelfAttention = SelfAttention;
  global.mlRuntime = Object.assign({}, global.mlRuntime || {}, runtime);
  if (typeof global.random !== "function") {
    global.random = randomBuiltin;
  }
  if (typeof global.randomInt !== "function") {
    global.randomInt = randomIntBuiltin;
  }
  if (typeof global.randomFloat !== "function") {
    global.randomFloat = randomFloatBuiltin;
  }
  if (typeof global.int !== "function") {
    global.int = coerceToInt;
  }
  if (typeof global.float !== "function") {
    global.float = coerceToFloat;
  }
  if (typeof global.string !== "function") {
    global.string = coerceToString;
  }
  if (typeof global.length !== "function") {
    global.length = lengthBuiltin;
  }
  if (typeof global.substring !== "function") {
    global.substring = substringBuiltin;
  }
  if (typeof global.indexOf !== "function") {
    global.indexOf = indexOfBuiltin;
  }
  if (typeof global.replace !== "function") {
    global.replace = replaceBuiltin;
  }
  if (typeof global.lower !== "function") {
    global.lower = lowerBuiltin;
  }
  if (typeof global.round !== "function") {
    global.round = roundBuiltin;
  }
  if (typeof global.sin !== "function") {
    global.sin = Math.sin;
  }
  if (typeof global.cos !== "function") {
    global.cos = Math.cos;
  }
  if (typeof global.asin !== "function") {
    global.asin = Math.asin;
  }
  if (typeof global.sqrt !== "function") {
    global.sqrt = Math.sqrt;
  }

  if (typeof module !== "undefined" && module.exports) {
    module.exports = global.mlRuntime;
  }
})(typeof globalThis !== "undefined" ? globalThis : window);
