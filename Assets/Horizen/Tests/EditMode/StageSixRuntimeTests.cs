using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;

namespace Horizen.Tests
{
    /// <summary>Validates the Lua-facing catalog without constructing a Play Mode character.</summary>
    public sealed class StageSixRuntimeTests
    {
        [Test]
        public void Catalog_ExposesInstalledTypesAndBoundedProperties()
        {
            var log = new RecordingGameLog();
            using var game = new GameApplication(log, new FakeAssetProvider());
            game.BeginStartup();
            game.Start(GameManifest.Parse(GameManifestTests.ValidJson), @"return {main=function()
                local abilities = Character.getTypes('ability')
                local jump, generic, ragdoll = nil, nil, nil
                for _,entry in ipairs(abilities) do
                    if entry.name == 'Jump' then jump=entry end
                    if entry.name == 'Generic' then generic=entry end
                    if entry.name == 'Ragdoll' then ragdoll=entry end
                    assert(entry.name ~= 'System.IO.File')
                end
                assert(jump and jump.canAdd and generic and generic.canAdd)
                if ragdoll then assert(not ragdoll.canAdd) end
                local hasForce=false
                for _,property in ipairs(jump.properties) do
                    if property.name=='Force' then hasForce=true end
                    assert(property.name~='Index' and property.name~='ActiveIndex')
                end
                assert(hasForce)
                local movement=Character.getTypes('movementType')
                local combat=false
                for _,entry in ipairs(movement) do if entry.name=='firstPersonCombat' then combat=true end end
                assert(combat and #Character.getTypes('effect')>0)
                assert(not pcall(Character.getTypes, 'System.Type'))
            end}", "Test", true);
            for (var i = 0; i < 10 && game.State == GameState.Starting; i++) game.Tick(0.1, 0.1);
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
        }
    }
}
