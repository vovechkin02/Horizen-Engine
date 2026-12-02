-- Opt-in integration helpers. Register this Lua module as an Addressable only for qualification.
-- Use an authored, server-owned UCC prefab prepared with CharacterReplication,
-- ScriptMovementAbility, LocalLookSource and native item abilities.
local Control = {}

function Control.grant(peer, avatar, policy)
    assert(Network.Control.validatePolicy(policy))
    assert(Network.Control.assign(peer, avatar, policy))
end

function Control.attachCamera(camera, offset)
    assert(Network.Control.getLocal() ~= nil)
    assert(Network.Control.attachCamera(camera, offset or Vector3.new(0, 1.6, -3)))
end

-- Call once per client update. Engine pacing limits actual messages to 20 per second.
function Control.update(horizontal, forward, look, aim, fire, slot, action)
    if not Network.Control.getLocalStatus().assigned then return false end
    return Network.Control.input({horizontal=horizontal, forward=forward, look=look,
        aim=aim, use={slot=slot, action=action, active=fire}})
end

function Control.reload(slot, action)
    return Network.Control.request("reload", {slot=slot, action=action})
end

function Control.release(peer)
    return Network.Control.revoke(peer)
end

return Control
