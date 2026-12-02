local Component = {}

function Component.awake(self)
    self.ticks = 0
    self.speed = self.config.speed or 45
    self.subscription = Events.on("sample.ping", function(value)
        Log.info("Sample component event: " .. value)
    end)
end

function Component.start(self)
    Log.info("Sample entity started: " .. self.entity:getName())
end

function Component.update(self, deltaTime)
    self.ticks = self.ticks + 1
    self.entity:rotate(Vector3.new(0, self.speed * deltaTime, 0))
end

function Component.onDestroy(self)
    Log.info("Sample component destroyed")
end

return Component
