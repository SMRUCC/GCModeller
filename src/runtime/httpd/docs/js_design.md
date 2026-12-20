# javascript web服务器设计

"G:\GCModeller\src\runtime\sciBASIC#\vs_solutions\JavaScript\LiteJs.vbproj"项目是一个javascript解释器引擎，在这个脚本引擎中，会负责解析javascript脚本代码为AST语法树，以及CLR interop互操作。在这个服务器中，一个web应用必须要有一个配置脚本文件，以及若干控制器脚本文件组成。G:\GCModeller\src\runtime\httpd\src\Flute\Flute.NET5.vbproj项目为web服务器的核心代码，负责监听端口，解析请求，执行控制器脚本，以及返回响应。"G:\GCModeller\src\runtime\httpd\src\FluteJS\FluteJS.vbproj"项目会在LiteJs.vbproj脚本解释器以及Flute.NET5.vbproj服务器核心代码的基础上，实现javascript脚本的执行，以及javascript脚本与CLR interop互操作。

在FluteJS.vbproj项目中构，会通过一个FileSystemWatcher对象来监听/script文件夹中所有文件的变化，当有文件被修改或者删除时，会重新加载对应的控制器javascript脚本文件。javascript脚本文件中的代码被FluteJS解析为AST语法树对象之后，会一直在内存中被缓存，直到FileSystemWatcher对象发现有新的javascript文件被修改或者删除，才会重新加载对应的控制器javascript脚本文件。假若javascript脚本文件解析出现了语法错误，则会忽略掉这个错误，内存中所缓存的之前被正确解析出来的旧javascript AST语法树对象并不会被更新，以维持服务器的正常运行，而是会在服务器日志(G:\GCModeller\src\runtime\sciBASIC#\Microsoft.VisualBasic.Core\src\ApplicationServices\Debugger\Logging\LogFile\LogFile.vb)中记录脚本解析语法错误的问题，直到出错的javascript脚本中的错误语法被修正后才会更新缓存的AST语法树对象。

## 控制器设计

在当前的这个基于javascript脚本的服务器设计中，一个javascript脚本文件就相当于一个文件夹。在一个javascript脚本中的符合特定签名的函数就是一个控制器。例如：

```javascript
// user.js

/**
 * 登录控制器
 * 
 * @param {string} account post payload value
 * @param {string} password post payload value
 * 
 * @post
 * @access *
*/
function login(account, password) {
    // 控制器路径为 /user/login
    response.success(1);
}

/**
 * 退出控制器
 * 
 * @post
 * @access user
*/
function logout() {
    // 控制器路径为 /user/logout
    response.error("invalid user token");
}

/**
 * 计费控制器
 * 
 * @param {string} from get query value
 * @param {string} to get query value
 * 
 * @get
 * @access user
*/
function billing(from, to) {
    // 控制器路径为 /user/info?from=2025-01-01&to=2025-01-31
    response.success({
        from: from, to: to,
        billing: 100.00
    });
}
```

需要用作为控制器的javascript函数需要在注释文档中通过@get,@post,@put,@delete等注释来进行。没有这些标记的javascript函数将不会被解析为具体的web控制器。控制器函数的参数将会被自动关联上请求中的url查询参数或者post中的payload参数。

在javascript函数的注释文档中，@access标记用于指定该控制器的访问权限，可以是user,admin,*等。其中*表示任何人都可以匿名访问该控制器。其他的字符串表示只能够拥有对应的角色标签的用户才可以进行访问。这个访问权限控制会需要通过一个继承了AccessController的对象来控制，AccessController的类型定义大致为：

```javascript
class AccessController {
    
    constructor() {
        this.access = {};
    }

    /**
     * 检查访问权限
     * @param {string} access 从控制器函数的注释文档中解析出来的``@access``访问权限标签文本字符串
     * 
     * @return 返回true表示可以访问当前的控制器，返回false则会相应的返回一个403错误
    */
    public checkAccess(access: string): boolean {
        // 可以在这里实现 日志/审计、请求追踪 ID

        if (access === "*") {
            return true;
        } else {
            // 通过cookie拿到后台session缓存数据，从cookie对应的session缓存数据中获取用户id，
            // 然后根据用户id查询数据库或者直接从session中读取用户角色标签相关的缓存数据来获取当前用户的角色信息
            // 返回比对结果
        }
    }
}
```

AccessController 访问控制对象在执行目标控制器函数之前，会被初始化，并运行checkAccess函数，假若checkAccess函数返回true，才会执行目标控制器函数，否则会直接返回一个403访问拒绝错误，不会再执行控制器函数代码。

假若javascript web服务器所监听的脚本文件夹位于/script中，则/script/user.js中的login控制器的访问路径为/user/login，logout控制器的访问路径为/user/logout。假若javascript脚本位于一个子文件夹中，则控制器路径相应的还要添加对应的子文件夹路径，例如/script/platform/user.js中的login控制器的访问路径为/platform/user/login，logout控制器的访问路径为/platform/user/logout。

`wwwroot`是提供给浏览器访问的静态资源文件夹，其中的浏览器端javascript、样式表、图片和html文件只会作为静态资源返回，不会被扫描为服务器控制器。控制器路由未命中时，服务器从`wwwroot`安全解析并返回GET请求对应的静态文件，目录路径回退到`index.html`。服务器端的控制器脚本只从`script`文件夹加载和热更新，不会作为静态资源暴露。

## http响应对象

在这个服务器中，有一个名称为``response``的全局对象，用于封装http响应对象。这个对象的类型定义大致为：

```javascript
class response {

    // 请注意，下面的两个函数都用于api响应输出。输出的json采用
    // G:\GCModeller\src\runtime\httpd\src\Flute\HttpMessage\JsonResponse.vb
    // 对象封装做json序列化
    // http响应代码都是200
    // 差异在code错误码上

    // 返回一个错误码为0的json响应结果
    success(value: any);
    // 返回一个错误码为500的json响应结果
    error(value: any, code: number = 500);

    // 返回服务器端渲染的html文档或者文本文档
    text(text:string, code:number = 200);
    // 返回一个二进制文件给浏览器请求
    // 传入字符串将会被当作为服务器上的文件路径
    // 传入ArrayBuffer将会被当作二进制数据直接返回给浏览器
    data(file: string|ArrayBuffer);
}
```

对于success和error这两个函数而言，调用这两个函数都是会立即结束当前的脚本执行流程的，例如：

```javascript
function login(account, password) {
    response.success(1);

    // 下面的代码都将不会被执行
    // 因为在调用了response.success或者response.error之后，整个控制器函数是立即结束执行了的
    console.log("this code will not be executed");
    throw "this error will never be thrown";
}    
```

与response对象关联的一个全局对象是request对象，用于封装http请求对象。例如可以通过request对象获取url,url查询参数，post对象，用户ip，浏览器UA字符串等。这个对象的类型定义大致为：

```javascript
class request {
    ua(): string;
    ip():string;
    url(): string;
    query(name: string): string;
    post(name: string): string;
}
```

## 后台会话缓存

在这个服务器架构中，还有一个名称为``session``的全局对象，负责读取cookie所关联的后台会话缓存数据。这个对象的类型定义大致为：

```javascript
class session {

    // readonly session id
    id(): string;

    // get value from the session cache
    get(name:string):any;
    // add or update value into the session cache
    set(name:string, value:any);
}
```

在web服务器中，用户的具体身份信息并不会直接存储在前端中，而是通过cookie中的session_id来关联后台的session缓存数据来进行存储的。在web服务器处理用户从网页前端传送来的控制器请求的时候，会首先从cookie中解析出session_id，然后根据session_id从数据库中或者从临时文件中获取session缓存数据，再根据session缓存数据中的用户缓存信息来进行访问权限控制。在执行完一个控制器函数之后，假若session中的值发生了变化（调用了session.set函数），则会将session数据进行保存更新

与session所关联的一个全局对象就是cookie对象，可以供控制器中的逻辑代码进行cookie设置，修改cookie值，或者读取cookie值，cookie对象的定义大致为：

```javascript
class cookie {

    get(name:string):string;
    // value为null时表示删除对应的cookie值
    set(name:string, value:string=null, options: {domain: string, path: string, expires: Date, httpOnly: boolean, secure: boolean} = {});
}
```

## 服务器配置代码

```javascript
// config.js
class accessController extends AccessController {
    
    // 用户在这里自行实现权限控制计算
    public checkAccess(access: string): boolean {

    }   
}

// http.run(port:number, accessController:AccessController, script:string, wwwroot:string);
http.run(80, new accessController(), "/script", "/wwwroot");
```

