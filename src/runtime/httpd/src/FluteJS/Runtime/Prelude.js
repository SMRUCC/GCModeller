class AccessController {
    constructor() {
        this.access = {};
    }

    checkAccess(access) {
        return false;
    }
}

class __Request {
    ua() { return __host.requestUa(); }
    ip() { return __host.requestIp(); }
    url() { return __host.requestUrl(); }
    query(name) { return __host.requestQuery(String(name)); }
    post(name) { return __host.requestPost(String(name)); }
}

class __Response {
    success(value) {
        __host.success(JSON.stringify(value === undefined ? null : value));
    }

    error(value, code) {
        __host.error(JSON.stringify(value === undefined ? null : value), code === undefined ? 500 : code);
    }

    text(text, code) {
        __host.text(text === undefined || text === null ? "" : String(text), code === undefined ? 200 : code);
    }

    data(value) {
        if (typeof value === "string") {
            __host.dataPath(value);
            return;
        }
        if (value !== null && value !== undefined && typeof value.toBase64 === "function") {
            __host.dataBase64(value.toBase64());
            return;
        }
        throw new Error("response.data expects a file path, ArrayBuffer or Uint8Array");
    }
}

class __Session {
    id() { return __host.sessionId(); }
    get(name) {
        var value = __host.sessionGet(String(name));
        return value === null || value === undefined ? undefined : JSON.parse(value);
    }
    set(name, value) {
        __host.sessionSet(String(name), JSON.stringify(value === undefined ? null : value));
    }
}

class __Cookie {
    get(name) { return __host.cookieGet(String(name)); }
    set(name, value, options) {
        options = options || {};
        var expires = "";
        if (options.expires) {
            expires = typeof options.expires.toUTCString === "function"
                ? options.expires.toUTCString()
                : String(options.expires);
        }
        __host.cookieSet(
            String(name),
            value === undefined || value === null ? null : String(value),
            options.domain === undefined || options.domain === null ? "" : String(options.domain),
            options.path === undefined || options.path === null ? "" : String(options.path),
            expires,
            options.httpOnly === true,
            options.secure === true,
            options.sameSite === undefined || options.sameSite === null ? "" : String(options.sameSite)
        );
    }
}

var request = new __Request();
var response = new __Response();
var session = new __Session();
var cookie = new __Cookie();
var __accessController = null;
var __access_label = "";

var http = {
    run: function (port, accessController, script, wwwroot) {
        __accessController = accessController;
        __host.setConfig(port, script, wwwroot);
    }
};

function __checkAccess(label) {
    var controller = __accessController;
    if (controller === null || controller === undefined || typeof controller.checkAccess !== "function") {
        throw new Error("config.js must pass an object with checkAccess(access) to http.run");
    }
    var result = controller.checkAccess(label);
    if (result === true) return true;
    if (result === false) return false;
    throw new Error("AccessController.checkAccess must return a boolean");
}
