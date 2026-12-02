using System;
using Horizen.Characters;
using Horizen.Characters.Construction;
using Horizen.Configuration;
using Horizen.Core;
using NUnit.Framework;
using UnityEngine;

namespace Horizen.Tests
{
    /// <summary>Validates construction recipes and exposes the new Lua configuration surface.</summary>
    public sealed class PriorityOneRuntimeTests
    {
        [Test]
        public void Ragdoll_RejectsInvalidModelAndBoneDefinitions()
        {
            Assert.Throws<ArgumentException>(() => new CharacterDefinition { ragdoll = true }.Validate());
            Assert.Throws<ArgumentException>(() => new CharacterRagdollDefinition { mass = float.NaN }.Validate());
            Assert.Throws<ArgumentException>(() => new CharacterRagdollDefinition { bones = new[] { new CharacterRagdollBoneDefinition { path = "A" }, new CharacterRagdollBoneDefinition { path = "A" } } }.Validate());
            var definition = new CharacterDefinition { model = "rig", ragdoll = true, ragdollSettings = new CharacterRagdollDefinition { bones = new[] { new CharacterRagdollBoneDefinition { path = "A" }, new CharacterRagdollBoneDefinition { path = "A/B", parent = "A" } } } };
            Assert.DoesNotThrow(definition.Validate);
            var copy = JsonUtility.FromJson<CharacterDefinition>(JsonUtility.ToJson(definition));
            copy.ragdollSettings.bones[0].path = "changed";
            Assert.That(definition.ragdollSettings.bones[0].path, Is.EqualTo("A"));
        }

        [Test]
        public void Bindings_ExposeConfigurationAndRejectInvalidRecipes()
        {
            var log = new RecordingGameLog();
            using var game = new GameApplication(log, new FakeAssetProvider());
            game.BeginStartup();
            game.Start(GameManifest.Parse(GameManifestTests.ValidJson), @"return {main=function()
                for _,name in ipairs({'clone','getDefinition','createFromDefinition','reconfigure'}) do assert(type(Character[name])=='function') end
                assert(not pcall(Character.create,{ragdoll=true}))
                assert(not pcall(Character.create,{model='rig',ragdoll={mass=-1}}))
                assert(not pcall(Character.create,{model='rig',ragdoll={bones={{path='a'},{path='a'}}}}))
                assert(not pcall(Character.create,{network={}}))
                local stomp,audio=false,false
                for _,entry in ipairs(Character.getTypes('effect')) do
                    if entry.name=='BossStomp' then stomp=entry.canAdd end
                    if entry.name=='PlayAudioClip' then audio=entry.canAdd and entry.requiresAssets end
                end
                assert(stomp and audio)
                assert(not pcall(Character.getDefinition,{}))
                assert(not pcall(Character.reconfigure,{},{}))
            end}", "Test", true);
            for (var i = 0; i < 20 && game.State == GameState.Starting; i++) game.Tick(0.1, 0.1);
            Assert.That(game.State, Is.EqualTo(GameState.Running), string.Join("; ", log.Errors));
        }
    }
}
