local Shared = {}

function Shared.message(name)
    return "Started " .. name .. " using Horizen " .. Engine.version
end

return Shared
