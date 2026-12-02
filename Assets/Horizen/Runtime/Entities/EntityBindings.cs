using System;
using Horizen.Assets;
using Horizen.Networking;
using Horizen.Lifetimes;
using Horizen.Scripting.Scheduling;
using MoonSharp.Interpreter;
using UnityEngine;
using static Horizen.Entities.LuaValues;

namespace Horizen.Entities
{
    /// <summary>Registers the public Stage 3 API with opaque, VM-local handles.</summary>
    internal sealed class EntityBindings
    {
        private readonly Script script;
        private readonly EntityService entities;
        private readonly LuaScheduler scheduler;
        private readonly AssetService assets;
        private readonly Func<CallbackArguments, int, ResourceScope> scope;

        internal EntityBindings(Script script, EntityService entities, LuaScheduler scheduler, AssetService assets,
            Func<CallbackArguments, int, ResourceScope> scope)
        {
            this.script = script;
            this.entities = entities;
            this.scheduler = scheduler;
            this.assets = assets;
            this.scope = scope;
        }

        internal void Register()
        {
            var entity = Module("Entity");
            Bind(entity, "create", 0, 2, args =>
            {
                var options = Options(args, 0);
                var record = entities.Create(Name(options, "Entity"), entities.CreationScope(scope(args, 1)), false);
                try { Configure(entities, record, options); return record.Handle; }
                catch { entities.RequestDestroy(record); throw; }
            });
            Bind(entity, "spawn", 1, 3, args =>
            {
                var address = String(args[0]);
                var options = Options(args, 1);
                var owner = entities.CreationScope(scope(args, 2));
                return scheduler.Token(assets.Instantiate(address, owner, lease =>
                {
                    var record = entities.Register((GameObject)lease.Value, owner, true, lease);
                    try { Configure(entities, record, options, preserveActive: true); return record.Handle; }
                    catch { entities.RequestDestroy(record); throw; }
                }));
            });
            Bind(entity, "fromInstance", 1, 2, args =>
            {
                var lease = assets.Resolve(args[0]);
                if (lease.Type != "instance") throw new ScriptRuntimeException("Expected an Addressable instance.");
                return entities.Register((GameObject)lease.Value, scope(args, 1), true, lease).Handle;
            });
            Bind(entity, "find", 1, 1, args =>
            {
                var id = args[0];
                if (id.Type != DataType.Number || id.Number < 1 || id.Number > 9007199254740991d || Math.Truncate(id.Number) != id.Number)
                    throw new ScriptRuntimeException("Expected an entity id.");
                return entities.Find((long)id.Number);
            });
            Bind(entity, "findByName", 1, 1, args => entities.FindByName(String(args[0])));
            Bind(entity, "getAll", 0, 0, args => entities.All());
            Bind(entity, "exists", 1, 1, args => DynValue.NewBoolean(entities.Resolve(args[0], false).Alive));
            Bind(entity, "destroy", 1, 1, args => { entities.DestroyLocal(entities.Resolve(args[0], false)); return DynValue.Nil; });
            Bind(entity, "attachScript", 3, 4, args => entities.Attach(entities.Resolve(args[0]), String(args[1]), args[2], args.Count == 4 ? args[3] : DynValue.Nil));

            var component = Module("Component");
            Bind(component, "add", 2, 2, args => Add(entities.Resolve(args[0]), String(args[1]), script));
            Bind(component, "get", 2, 2, args => Get(entities.Resolve(args[0]), String(args[1]), script));
            Bind(component, "has", 2, 2, args => DynValue.NewBoolean(!Get(entities.Resolve(args[0]), String(args[1]), script).IsNil()));
            Bind(component, "setScriptEnabled", 2, 2, args => { var instance = entities.ResolveScript(args[0]); ExecutionPolicy.RequireMutation(instance.Scope); instance.Enabled = Boolean(args[1]); return DynValue.Nil; });
            Bind(component, "removeScript", 1, 1, args => { entities.RemoveScript(entities.ResolveScript(args[0])); return DynValue.Nil; });
            Bind(component, "getScriptState", 1, 1, args => { var instance = entities.ResolveScript(args[0]); ExecutionPolicy.RequireMutation(instance.Scope); return instance.Self; });

            var events = Module("Events");
            Bind(events, "on", 2, 3, args => entities.Events.Subscribe("global:" + String(args[0]), args[1], scope(args, 2)));
            Bind(events, "once", 2, 3, args => entities.Events.Subscribe("global:" + String(args[0]), args[1], scope(args, 2), true));
            Bind(events, "off", 1, 1, args => DynValue.NewBoolean(entities.Events.Unsubscribe(args[0])));
            Bind(events, "emit", 1, 2, args => { entities.Events.Emit("global:" + String(args[0]), args.Count == 2 ? args[1] : DynValue.Nil); return DynValue.Nil; });

            var vectors = Module("Vector3");
            Bind(vectors, "new", 3, 3, args => Vector(script, new Vector3(Number(args[0]), Number(args[1]), Number(args[2]))));
            Bind(vectors, "zero", 0, 0, args => Vector(script, Vector3.zero));
            Bind(vectors, "add", 2, 2, args => Vector(script, Vector(args[0]) + Vector(args[1])));
            Bind(vectors, "subtract", 2, 2, args => Vector(script, Vector(args[0]) - Vector(args[1])));
            Bind(vectors, "scale", 2, 2, args => Vector(script, Vector(args[0]) * Number(args[1])));
            Bind(vectors, "dot", 2, 2, args => DynValue.NewNumber(Vector3.Dot(Vector(args[0]), Vector(args[1]))));
            Bind(vectors, "cross", 2, 2, args => Vector(script, Vector3.Cross(Vector(args[0]), Vector(args[1]))));
            Bind(vectors, "magnitude", 1, 1, args => DynValue.NewNumber(Vector(args[0]).magnitude));
            Bind(vectors, "normalize", 1, 1, args => Vector(script, Vector(args[0]).normalized));
            var rotations = Module("Quaternion");
            Bind(rotations, "identity", 0, 0, args => Rotation(script, Quaternion.identity));
            Bind(rotations, "euler", 1, 1, args => Rotation(script, Quaternion.Euler(Vector(args[0]))));
            Bind(rotations, "new", 4, 4, args =>
            {
                var value = Rotation(script, new Quaternion(Number(args[0]), Number(args[1]), Number(args[2]), Number(args[3])));
                return Rotation(script, Rotation(value));
            });
            Bind(rotations, "multiply", 2, 2, args => Rotation(script, Rotation(args[0]) * Rotation(args[1])));

            Module("Transform");
            // Lua wrapper awaits module loading without nesting or reentering the VM.
            script.DoString(@"local load = Modules.load
local start = Task.start
local wait = await
local attach = Entity.attachScript
function Entity.addScript(entity, module, config, scope)
    return start(function()
        local definition = wait(load(module, scope))
        return attach(entity, module, definition, config)
    end, scope)
end", null, "Horizen/entity-prelude");
            Horizen.Development.ApiContracts.Record(entity, "addScript", 2, 4, false);
            var transform = script.Globals.Get("Transform").Table;
            Forward("getPosition", 1, 1);
            Forward("setPosition", 2, 2);
            Forward("getLocalPosition", 1, 1);
            Forward("setLocalPosition", 2, 2);
            Forward("getRotation", 1, 1);
            Forward("setRotation", 2, 2);
            Forward("getLocalRotation", 1, 1);
            Forward("setLocalRotation", 2, 2);
            Forward("getScale", 1, 1);
            Forward("setScale", 2, 2);
            Forward("getForward", 1, 1);
            Forward("getRight", 1, 1);
            Forward("getUp", 1, 1);
            Forward("translate", 2, 3);
            Forward("rotate", 2, 3);
            Forward("lookAt", 2, 2);
            Forward("getParent", 1, 1);
            Forward("setParent", 2, 3);
            Forward("getChildren", 1, 1);

            void Forward(string name, int min, int max)
            {
                Bind(transform, name, min, max, (context, args) =>
                {
                    var record = entities.Resolve(args[0], requireAlive: false);
                    return record.Handle.Table.Get(name).Callback.Invoke(context, args.GetArray());
                });
            }
        }

        internal static void PopulateHandle(EntityService service, EntityRecord record, Script script)
        {
            var table = record.Handle.Table;
            void Check(CallbackArguments args, bool alive = true)
            {
                if (service.Resolve(args[0], alive) != record) throw new ScriptRuntimeException("Expected this entity handle.");
            }
            Bind(table, "isAlive", 1, 1, args => { Check(args, false); return DynValue.NewBoolean(record.Alive); });
            Bind(table, "getId", 1, 1, args => { Check(args, false); return DynValue.NewNumber(record.Id); });
            Bind(table, "getName", 1, 1, args => { Check(args); return DynValue.NewString(record.Object.name); });
            Bind(table, "setName", 2, 2, args => { Check(args); NetworkAuthority.RequireScriptMutation(record); record.Object.name = String(args[1]); return DynValue.Nil; });
            Bind(table, "setActive", 2, 2, args => { Check(args); NetworkAuthority.RequireScriptMutation(record); service.RequireHierarchyOwnership(record); record.Object.SetActive(Boolean(args[1])); return DynValue.Nil; });
            Bind(table, "isActive", 1, 1, args => { Check(args); return DynValue.NewBoolean(record.Object.activeInHierarchy); });
            Bind(table, "isActiveSelf", 1, 1, args => { Check(args); return DynValue.NewBoolean(record.Object.activeSelf); });
            Bind(table, "destroy", 1, 1, args => { Check(args, false); service.DestroyLocal(record); return DynValue.Nil; });
            Bind(table, "getPosition", 1, 1, args => { Check(args); return Vector(script, record.Object.transform.position); });
            Bind(table, "setPosition", 2, 2, args => { Check(args); NetworkAuthority.RequireScriptMutation(record); service.RequireHierarchyOwnership(record); record.Object.transform.position = Vector(args[1]); return DynValue.Nil; });
            Bind(table, "getLocalPosition", 1, 1, args => { Check(args); return Vector(script, record.Object.transform.localPosition); });
            Bind(table, "setLocalPosition", 2, 2, args => { Check(args); NetworkAuthority.RequireScriptMutation(record); service.RequireHierarchyOwnership(record); record.Object.transform.localPosition = Vector(args[1]); return DynValue.Nil; });
            Bind(table, "getRotation", 1, 1, args => { Check(args); return Rotation(script, record.Object.transform.rotation); });
            Bind(table, "setRotation", 2, 2, args => { Check(args); NetworkAuthority.RequireScriptMutation(record); service.RequireHierarchyOwnership(record); record.Object.transform.rotation = Rotation(args[1]); return DynValue.Nil; });
            Bind(table, "getLocalRotation", 1, 1, args => { Check(args); return Rotation(script, record.Object.transform.localRotation); });
            Bind(table, "setLocalRotation", 2, 2, args => { Check(args); NetworkAuthority.RequireScriptMutation(record); service.RequireHierarchyOwnership(record); record.Object.transform.localRotation = Rotation(args[1]); return DynValue.Nil; });
            Bind(table, "getScale", 1, 1, args => { Check(args); return Vector(script, record.Object.transform.localScale); });
            Bind(table, "setScale", 2, 2, args => { Check(args); NetworkAuthority.RequireScriptMutation(record); service.RequireHierarchyOwnership(record); record.Object.transform.localScale = Vector(args[1]); return DynValue.Nil; });
            Bind(table, "getForward", 1, 1, args => { Check(args); return Vector(script, record.Object.transform.forward); });
            Bind(table, "getRight", 1, 1, args => { Check(args); return Vector(script, record.Object.transform.right); });
            Bind(table, "getUp", 1, 1, args => { Check(args); return Vector(script, record.Object.transform.up); });
            Bind(table, "translate", 2, 3, args => { Check(args); NetworkAuthority.RequireScriptMutation(record); service.RequireHierarchyOwnership(record); record.Object.transform.Translate(Vector(args[1]), args.Count == 3 && Boolean(args[2]) ? Space.World : Space.Self); return DynValue.Nil; });
            Bind(table, "rotate", 2, 3, args => { Check(args); NetworkAuthority.RequireScriptMutation(record); service.RequireHierarchyOwnership(record); record.Object.transform.Rotate(Vector(args[1]), args.Count == 3 && Boolean(args[2]) ? Space.World : Space.Self); return DynValue.Nil; });
            Bind(table, "lookAt", 2, 2, args => { Check(args); NetworkAuthority.RequireScriptMutation(record); service.RequireHierarchyOwnership(record); var target = Vector(args[1]); if ((target - record.Object.transform.position).sqrMagnitude > 0.000001f) record.Object.transform.LookAt(target); return DynValue.Nil; });
            Bind(table, "getParent", 1, 1, args => { Check(args); var parent = record.Object.transform.parent; return parent == null ? DynValue.Nil : service.Wrap(parent.gameObject); });
            Bind(table, "setParent", 2, 3, args => { Check(args); NetworkAuthority.RequireScriptMutation(record); Parent(service, record, args[1], args.Count < 3 || Boolean(args[2])); return DynValue.Nil; });
            Bind(table, "getChildren", 1, 1, args =>
            {
                Check(args);
                var values = new Table(script);
                var transform = record.Object.transform;
                for (var i = 0; i < transform.childCount; i++) values.Set(i + 1, service.Wrap(transform.GetChild(i).gameObject));
                return DynValue.NewTable(values);
            });
            Bind(table, "addComponent", 2, 2, args => { Check(args); NetworkAuthority.RequireScriptMutation(record); return Add(record, String(args[1]), script); });
            Bind(table, "getComponent", 2, 2, args => { Check(args); return Get(record, String(args[1]), script); });
            Bind(table, "hasComponent", 2, 2, args => { Check(args); return DynValue.NewBoolean(!Get(record, String(args[1]), script).IsNil()); });
            Bind(table, "removeScript", 2, 2, args => { Check(args); service.RemoveScript(service.ResolveScript(args[1], record)); return DynValue.Nil; });
            // Fetch the Lua wrapper, not a CLR callback, so colon calls return a normal task token.
            table.Set("addScript", script.Globals.Get("Entity").Table.Get("addScript"));
            Bind(table, "on", 3, 3, args => { Check(args); return service.Events.Subscribe(record.Id + ":" + String(args[1]), args[2], service.CallbackScope, targetScope: record.Scope); });
            Bind(table, "once", 3, 3, args => { Check(args); return service.Events.Subscribe(record.Id + ":" + String(args[1]), args[2], service.CallbackScope, true, record.Scope); });
            Bind(table, "off", 2, 2, args => { Check(args); return DynValue.NewBoolean(service.Events.Unsubscribe(args[1])); });
            Bind(table, "emit", 2, 3, args => { Check(args); NetworkAuthority.RequireScriptMutation(record); service.Events.Emit(record.Id + ":" + String(args[1]), args.Count == 3 ? args[2] : DynValue.Nil); return DynValue.Nil; });
        }

        private static DynValue Add(EntityRecord record, string type, Script script)
        {
            ExecutionPolicy.RequireAllocation(record.Scope);
            NetworkAuthority.RequireLocalHierarchy(record.Object);
            var nativeType = NativeComponents.TypeFor(type);
            if ((typeof(Rigidbody).IsAssignableFrom(nativeType) || typeof(Collider).IsAssignableFrom(nativeType)) &&
                record.Object.GetComponentInParent<Opsive.UltimateCharacterController.Character.UltimateCharacterLocomotion>(true) != null)
                throw new ScriptRuntimeException("Use the UCC construction API for character physics components.");
            var existing = record.Object.GetComponent(nativeType);
            if (existing != null) throw new ScriptRuntimeException($"Component '{type}' already exists.");
            return NativeComponents.Handle(script, record, record.Object.AddComponent(nativeType), type);
        }

        private static DynValue Get(EntityRecord record, string type, Script script) => NativeComponents.Handle(script, record, record.Object.GetComponent(NativeComponents.TypeFor(type)), type);

        private static Table Options(CallbackArguments args, int index) => index >= args.Count || args[index].IsNil() ? null : LuaValues.Table(args[index]);
        private static string Name(Table options, string fallback) => options == null || options.Get("name").IsNil() ? fallback : String(options.Get("name"));

        private static void Configure(EntityService service, EntityRecord record, Table options, bool preserveActive = false)
        {
            if (options != null)
            {
                if (!options.Get("name").IsNil()) record.Object.name = String(options.Get("name"));
                if (!options.Get("parent").IsNil()) Parent(service, record, options.Get("parent"), false);
                if (!options.Get("position").IsNil()) record.Object.transform.position = Vector(options.Get("position"));
                if (!options.Get("rotation").IsNil()) record.Object.transform.rotation = Rotation(options.Get("rotation"));
                if (!options.Get("scale").IsNil()) record.Object.transform.localScale = Vector(options.Get("scale"));
                if (!options.Get("active").IsNil()) { record.Object.SetActive(Boolean(options.Get("active"))); return; }
            }
            if (!preserveActive) record.Object.SetActive(true);
        }

        internal static void Parent(EntityService service, EntityRecord record, DynValue value, bool world)
        {
            NetworkAuthority.RequireScriptMutation(record);
            service.RequireHierarchyOwnership(record);
            var parentRecord = value.IsNil() ? null : service.Resolve(value);
            if (parentRecord != null) NetworkAuthority.RequireScriptMutation(parentRecord);
            var parent = parentRecord?.Object.transform;
            var old = record.Object.transform.parent;
            if (old != null && service.TryGetRegistered(old.gameObject, out var oldRecord)) ExecutionPolicy.RequireMutation(oldRecord.Scope);
            if (parent != null && (parent == record.Object.transform || parent.IsChildOf(record.Object.transform))) throw new ScriptRuntimeException("Parent would create a hierarchy cycle.");
            if (parent != null && parent.gameObject.scene != record.Object.scene)
                throw new ScriptRuntimeException("Cross-scene parenting is not supported; create the entity in the target scene scope.");
            record.Object.transform.SetParent(parent, world);
        }

        private Table Module(string name)
        {
            var table = new Table(script);
            script.Globals.Set(name, DynValue.NewTable(table));
            return table;
        }
    }
}
