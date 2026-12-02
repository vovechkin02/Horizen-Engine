namespace Horizen.Scripting.Modules
{
    /// <summary>Trusted Lua glue keeps module execution in the current coroutine and instruction budget.</summary>
    internal static class LuaPrelude
    {
        internal const string Source = @"
local native = __horizen_native
local yield = coroutine.yield
local protectedCall = pcall
local raise = error
local start = Task.start
local loaded = {}
local revisions = {}
local loading = {}
local depth = 0
__horizen_native = nil
coroutine = nil

function await(operation)
    if depth > 0 then raise('Module initialization cannot await', 2) end
    native.checkOperation(operation)
    local ok, value = yield(operation)
    if not ok then raise(value, 2) end
    return value
end
local wait = await

function require(name)
    if type(name) ~= 'string' then raise('Expected a module name', 2) end
    local revision = native.moduleRevision(name)
    if loaded[name] ~= nil and revisions[name] == revision then return loaded[name] end
    if loading[name] then raise('Cyclic require: ' .. name, 2) end
    local chunk = native.compileModule(name)
    loading[name] = true
    depth = depth + 1
    local ok, value = protectedCall(chunk)
    depth = depth - 1
    loading[name] = nil
    if not ok then raise(value, 2) end
    if value == nil then value = true end
    loaded[name] = value
    revisions[name] = revision
    return value
end
local requireModule = require
local valueType = type
local getMember = rawget

-- A stable forwarding callback resolves the current module on each invocation.
-- Do not use this for in-flight coroutine replacement or a module's own initializer.
function Modules.follow(name, member)
    if valueType(name) ~= 'string' or valueType(member) ~= 'string' then raise('Expected module and member names', 2) end
    return function(...)
        local module = requireModule(name)
        if valueType(module) ~= 'table' then raise('Forwarded module must return a table', 2) end
        local callback = getMember(module, member)
        if valueType(callback) ~= 'function' then raise('Forwarded module member must be a function', 2) end
        return callback(...)
    end
end

function Modules.load(name, scope)
    return start(function()
        wait(native.loadModule(name, scope))
        return requireModule(name)
    end, scope)
end
";
    }
}
