using System.Collections;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.Xna.Framework;
using UWGame.ClientSide.Renderables;
using UWGame.Mods;
using UWGame.SimSide.Entities;
using UWGame.SimSide.Entities.Biological;

namespace UnclaimedWorld.Test
{
    /// <summary>
    /// tripleacoder, #dev_chat_with_claude, 2026-10-28: "i mostly need a way to see the goal tree.
    /// It can be quite large, so there is no room in the side panel." DebugMonitorMod serves it to
    /// a browser instead. What can be checked without a game running: the page, the answer when no
    /// game is, the field reader, and that a real browser request gets through.
    /// </summary>
    [TestClass]
    [DoNotParallelize]
    public sealed class DebugMonitorTests
    {
        [TestMethod]
        public void ThePage_IsServedAtTheRoot_AndNothingElseIs()
        {
            string page = DebugMonitorMod.Respond("/", null, out string type, out int status);
            Assert.AreEqual(200, status);
            StringAssert.StartsWith(type, "text/html");
            StringAssert.Contains(page, "<title>UW debug monitor</title>");
            StringAssert.Contains(page, "/api/state", "the page asks for the snapshot");
            StringAssert.Contains(page, "Kill entity");
            StringAssert.Contains(page, "sendCommand(\"damage\")");
            StringAssert.Contains(page, "sendCommand(\"restoreCondition\")");
            StringAssert.Contains(page, "!d.hasCondition");
            StringAssert.Contains(page, "oninput = scheduleTransform");
            StringAssert.Contains(page, "Play animation");
            StringAssert.Contains(page, "Reset model");

            DebugMonitorMod.Respond("/secrets", null, out _, out status);
            Assert.AreEqual(404, status);
        }

        [TestMethod]
        public void Kill_IsAvailableOnlyForLivingBiologicalEntities()
        {
            var canKill = typeof(DebugMonitorMod).GetMethod("CanKill", BindingFlags.Static | BindingFlags.NonPublic)!;
            bool Eligible(Entity? entity) => (bool)canKill.Invoke(null, new object?[] { entity })!;
            var entity = (Entity)RuntimeHelpers.GetUninitializedObject(typeof(Entity));
            var type = new EntityType();
            typeof(Entity).GetProperty("EntityType")!.SetValue(entity, type);

            Assert.IsFalse(Eligible(null));
            Assert.IsFalse(Eligible(entity));
            type.BiologicalType = new BiologicalType();
            Assert.IsTrue(Eligible(entity));
            entity.IsDead = true;
            Assert.IsFalse(Eligible(entity));
        }

        [TestMethod]
        public void ConditionCommands_DamageAndRestoreLeavesAndCompositeIntegrity()
        {
            Entity NewEntity()
            {
                var entity = (Entity)RuntimeHelpers.GetUninitializedObject(typeof(Entity));
                entity.Components = new();
                typeof(Entity).GetProperty("EntityType")!.SetValue(entity, new EntityType("condition-test")
                {
                    NonLivingType = new NonLivingType { IntegrityWeightInCondition = 0.5f, Repairability = 1f }
                });
                var condition = (NonLivingEntity)RuntimeHelpers.GetUninitializedObject(typeof(NonLivingEntity));
                condition.Parent = entity;
                condition.Condition = 1f;
                condition.MaxCondition = 1f;
                entity.Components[typeof(NonLivingEntity)] = condition;
                return entity;
            }

            var root = NewEntity();
            var first = NewEntity();
            var second = NewEntity();
            root.Parts = new List<Entity> { first, second };
            first.PartOf = root;
            second.PartOf = root;
            var apply = typeof(DebugMonitorMod).GetMethod("ApplyConditionCommand", BindingFlags.Static | BindingFlags.NonPublic)!;
            void Apply(string action, Entity? entity) => apply.Invoke(null, new object?[] { action, entity });

            Apply("damage", root);
            Assert.AreEqual(0.9f, first.NonLivingEntity.Condition, 0.0001f);
            Assert.AreEqual(0.9f, second.NonLivingEntity.Condition, 0.0001f);
            Assert.AreEqual(0.9f, root.NonLivingEntity.Integrity!.Value, 0.0001f);
            Assert.AreEqual(0.9f, root.NonLivingEntity.Condition, 0.0001f);
            Assert.AreEqual(0.97f, first.NonLivingEntity.MaxCondition, 0.0001f);
            Apply("damage", root);
            Assert.AreEqual(0.8f, root.NonLivingEntity.Condition, 0.0001f);
            Apply("restoreCondition", root);
            Assert.AreEqual(1f, first.NonLivingEntity.Condition, 0.0001f);
            Assert.AreEqual(1f, second.NonLivingEntity.Condition, 0.0001f);
            Assert.AreEqual(1f, first.NonLivingEntity.MaxCondition, 0.0001f);
            Assert.AreEqual(1f, root.NonLivingEntity.Integrity!.Value, 0.0001f);
            Assert.AreEqual(1f, root.NonLivingEntity.Condition, 0.0001f);
            Apply("damage", first);
            Assert.AreEqual(0.9f, first.NonLivingEntity.Condition, 0.0001f);
            Apply("restoreCondition", first);
            Assert.AreEqual(1f, first.NonLivingEntity.Condition, 0.0001f);
            Apply("damage", null);
            StringAssert.Contains((string)typeof(DebugMonitorMod).GetField("commandResult", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!, "failed");
        }

        [TestMethod]
        public void WithNoGameRunning_TheSnapshotSaysSo_AsJson()
        {
            using var doc = JsonDocument.Parse(DebugMonitorMod.Snapshot());
            Assert.IsFalse(doc.RootElement.GetProperty("game").GetBoolean());
            StringAssert.Contains(doc.RootElement.GetProperty("message").GetString(), "No game");
        }

        private sealed class Node
        {
            public string Name { get; set; } = "root";
            public Node Next;
            public List<int> Numbers = new() { 1, 2, 3 };
            public Dictionary<string, float> Scores = new() { ["food"] = 0.5f };
        }

        [TestMethod]
        public void TheFieldReader_ShowsFieldsCollectionsAndPropertyNames_AndStopsAtACycle()
        {
            var a = new Node();
            a.Next = a;
            int budget = DebugMonitorMod.TreeBudget;
            var tree = DebugMonitorMod.Inspect("a", a, 4, ref budget, new HashSet<object>(ReferenceEqualityComparer.Instance));
            string json = JsonSerializer.Serialize(tree);

            StringAssert.Contains(json, "\"n\":\"Name\"", "an auto-property reads as its name, not <Name>k__BackingField");
            StringAssert.Contains(json, "\"v\":\"root\"");
            StringAssert.Contains(JsonSerializer.Serialize(tree, new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }), "List<Int32>, 3 items", "a generic type as C# writes it");
            StringAssert.Contains(json, "\"n\":\"food\",\"v\":\"0.5\"");
            StringAssert.Contains(json, "(shown above)", "a cycle ends instead of recursing");
        }

        [TestMethod]
        public void TheFieldReader_StopsAtItsBudget()
        {
            var big = Enumerable.Range(0, 100).Select(i => new Node()).ToList();
            int budget = 50;
            DebugMonitorMod.Inspect("big", big, 6, ref budget, new HashSet<object>(ReferenceEqualityComparer.Instance));
            Assert.IsLessThanOrEqualTo(0, budget);
            Assert.IsGreaterThan(-5, budget, "a node or so past the budget, not the whole list");
        }

        [TestMethod]
        public void ABrowser_GetsThePageAndTheSnapshot_OverLocalhost()
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            int port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();

            Assert.IsTrue(DebugMonitorMod.StartServer(port), "listens on a free localhost port");
            try
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
                string page = http.GetStringAsync($"http://localhost:{port}/").Result;
                StringAssert.Contains(page, "UW debug monitor");
                string state = http.GetStringAsync($"http://localhost:{port}/api/state?cat=creatures&id=12").Result;
                using var doc = JsonDocument.Parse(state);
                Assert.AreEqual(JsonValueKind.False, doc.RootElement.GetProperty("game").ValueKind);
            }
            finally
            {
                DebugMonitorMod.StopServer();
            }
            Assert.IsNull(DebugMonitorMod.Url, "stopped");
        }

        [TestMethod]
        public void DebugTransforms_UseAbsoluteAnglesAndScaleAttachedModelsAroundTheirAnchor()
        {
            var model = new RenderAsModel(null!, null!);
            Matrix original = Matrix.CreateScale(2f) * Matrix.CreateTranslation(3f, 4f, 5f);
            Assert.AreEqual(original, model.DebugAttachedTransform(original));
            model.DebugYaw = MathHelper.PiOver2;
            model.DebugScale = 1.5f;
            Matrix transformed = model.DebugAttachedTransform(original);
            Assert.AreEqual(original.Translation, transformed.Translation);
            Assert.AreEqual(3f, transformed.Right.Length(), 0.0001f);
            Assert.AreEqual(3f, transformed.Up.Length(), 0.0001f);
            Assert.AreEqual(3f, transformed.Forward.Length(), 0.0001f);
            Assert.AreEqual(0f, transformed.Forward.X, 0.0001f);
            Assert.AreEqual(-3f, transformed.Forward.Y, 0.0001f);
            model.DebugPitch = MathHelper.PiOver2;
            Matrix pitched = RenderAsModel.DebugOrientation(model.DebugYaw.Value, model.DebugPitch, 0f);
            Assert.AreEqual(1f, pitched.Forward.Length(), 0.0001f);
            Assert.AreEqual(1f, Math.Abs(pitched.Forward.Z), 0.0001f);
            Assert.AreEqual(0f, Vector3.Dot(pitched.Forward, pitched.Up), 0.0001f);
        }

        [TestMethod]
        public void StopServer_ClearsTransientModelTransform()
        {
            var model = new RenderAsModel(null!, null!) { DebugYaw = 1f, DebugPitch = 2f, DebugRoll = 3f, DebugScale = 4f };
            var flags = BindingFlags.Static | BindingFlags.NonPublic;
            typeof(DebugMonitorMod).GetField("previewModel", flags)!.SetValue(null, model);
            typeof(DebugMonitorMod).GetField("previewId", flags)!.SetValue(null, 12L);
            DebugMonitorMod.StopServer();
            Assert.IsNull(model.DebugYaw);
            Assert.AreEqual(0f, model.DebugPitch);
            Assert.AreEqual(0f, model.DebugRoll);
            Assert.AreEqual(1f, model.DebugScale);
            Assert.IsNull(typeof(DebugMonitorMod).GetField("previewModel", flags)!.GetValue(null));
        }

        [TestMethod]
        public async Task Commands_ArePostOnlyOriginCheckedAndBoundToTheSnapshotSession()
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            int port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();

            Assert.IsTrue(DebugMonitorMod.StartServer(port));
            try
            {
                using var http = new HttpClient { BaseAddress = new Uri($"http://localhost:{port}/"), Timeout = TimeSpan.FromSeconds(10) };
                const string command = "/api/command?action=destroy&id=12&session=test-session";
                const string kill = "/api/command?action=kill&id=56&session=test-session";
                const string damage = "/api/command?action=damage&id=12&session=test-session";
                const string restore = "/api/command?action=restoreCondition&id=12&session=test-session";
                Assert.AreEqual(HttpStatusCode.MethodNotAllowed, (await http.GetAsync(damage)).StatusCode);
                Assert.AreEqual(HttpStatusCode.MethodNotAllowed, (await http.GetAsync(restore)).StatusCode);
                Assert.AreEqual(HttpStatusCode.MethodNotAllowed, (await http.GetAsync(command)).StatusCode);
                Assert.AreEqual(HttpStatusCode.MethodNotAllowed, (await http.GetAsync(kill)).StatusCode);
                Assert.AreEqual(HttpStatusCode.Forbidden, (await http.PostAsync(command, null)).StatusCode);

                async Task<HttpStatusCode> Send(string path, string? origin = null)
                {
                    using var request = new HttpRequestMessage(HttpMethod.Post, path);
                    request.Headers.Add("X-UW-Debug-Monitor", "1");
                    if (origin != null) request.Headers.Add("Origin", origin);
                    using var response = await http.SendAsync(request);
                    return response.StatusCode;
                }

                Assert.AreEqual(HttpStatusCode.Forbidden, await Send(command, "https://example.com"));
                Assert.AreEqual(HttpStatusCode.Forbidden, await Send(kill, "https://example.com"));
                Assert.AreEqual(HttpStatusCode.Forbidden, await Send(damage, "https://example.com"));
                Assert.AreEqual(HttpStatusCode.Forbidden, await Send(restore, "https://example.com"));
                Assert.AreEqual(HttpStatusCode.BadRequest, await Send("/api/command?action=damage&id=-1"));
                Assert.AreEqual(HttpStatusCode.BadRequest, await Send("/api/command?action=restoreCondition&id=-1"));
                Assert.AreEqual(HttpStatusCode.BadRequest, await Send("/api/command?action=destroy&id=-1"));
                Assert.AreEqual(HttpStatusCode.BadRequest, await Send("/api/command?action=kill&id=-1"));
                Assert.AreEqual(HttpStatusCode.BadRequest, await Send("/api/command?action=other&id=12"));
                Assert.AreEqual(HttpStatusCode.Conflict, await Send(command));
                Assert.AreEqual(HttpStatusCode.Conflict, await Send(kill));
                Assert.AreEqual(HttpStatusCode.Conflict, await Send(damage));
                Assert.AreEqual(HttpStatusCode.Conflict, await Send(restore));

                var flags = BindingFlags.Static | BindingFlags.NonPublic;
                typeof(DebugMonitorMod).GetField("sessionToken", flags)!.SetValue(null, "test-session");
                var clock = (System.Diagnostics.Stopwatch)typeof(DebugMonitorMod).GetField("clock", flags)!.GetValue(null)!;
                typeof(DebugMonitorMod).GetField("lastSnapshotMs", flags)!.SetValue(null, clock.ElapsedMilliseconds);
                Assert.AreEqual(HttpStatusCode.Conflict, await Send("/api/command?action=destroy&id=12&session=old"));
                Assert.AreEqual(HttpStatusCode.Conflict, await Send("/api/command?action=kill&id=56&session=old"));
                const string transform = "/api/command?action=transform&id=12&session=test-session&yaw=90&pitch=-20&roll=30&scale=1.5";
                const string play = "/api/command?action=play&id=12&session=test-session&animation=walk&loop=true";
                Assert.AreEqual(HttpStatusCode.BadRequest, await Send(transform.Replace("yaw=90", "yaw=NaN")));
                Assert.AreEqual(HttpStatusCode.BadRequest, await Send(transform.Replace("scale=1.5", "scale=0")));
                Assert.AreEqual(HttpStatusCode.BadRequest, await Send(transform.Replace("pitch=-20", "pitch=181")));
                Assert.AreEqual(HttpStatusCode.BadRequest, await Send(play.Replace("loop=true", "loop=maybe")));
                Assert.AreEqual(HttpStatusCode.BadRequest, await Send(play.Replace("animation=walk", "animation=")));
                Assert.AreEqual(HttpStatusCode.Conflict, await Send(transform.Replace("session=test-session", "session=old")));
                Assert.AreEqual(HttpStatusCode.Accepted, await Send(command, $"http://localhost:{port}"));
                Assert.AreEqual(HttpStatusCode.Accepted, await Send(kill, $"http://localhost:{port}"));
                Assert.AreEqual(HttpStatusCode.Accepted, await Send(transform));
                Assert.AreEqual(HttpStatusCode.Accepted, await Send(play));
                Assert.AreEqual(HttpStatusCode.Accepted, await Send(damage));
                Assert.AreEqual(HttpStatusCode.Accepted, await Send(restore));
                Assert.AreEqual(HttpStatusCode.Conflict, await Send(damage.Replace("session=test-session", "session=old")));
                Assert.AreEqual(HttpStatusCode.Conflict, await Send(restore.Replace("session=test-session", "session=old")));
                await http.GetAsync("/api/state?cat=creatures&id=34");

                var queue = (IEnumerable)typeof(DebugMonitorMod).GetField("commands", flags)!.GetValue(null)!;
                object[] queued = queue.Cast<object>().ToArray();
                Assert.AreEqual(6, queued.Length);
                Assert.AreEqual("damage", queued[4].GetType().GetProperty("Action")!.GetValue(queued[4]));
                Assert.AreEqual("restoreCondition", queued[5].GetType().GetProperty("Action")!.GetValue(queued[5]));
                Assert.AreEqual(12L, queued[4].GetType().GetProperty("EntityId")!.GetValue(queued[4]));
                Assert.AreEqual(12L, queued[5].GetType().GetProperty("EntityId")!.GetValue(queued[5]));
                object? Value(int index, string property) => queued[index].GetType().GetProperty(property)!.GetValue(queued[index]);
                Assert.AreEqual("test-session", Value(0, "Session"));
                Assert.AreEqual(12L, Value(0, "EntityId"), "a later selection must not change the command target");
                Assert.AreEqual("destroy", Value(0, "Action"));
                Assert.AreEqual(56L, Value(1, "EntityId"));
                Assert.AreEqual("kill", Value(1, "Action"));
                Assert.AreEqual(90f, Value(2, "Yaw"));
                Assert.AreEqual(-20f, Value(2, "Pitch"));
                Assert.AreEqual(30f, Value(2, "Roll"));
                Assert.AreEqual(1.5f, Value(2, "Scale"));
                Assert.AreEqual("walk", Value(3, "Animation"));
                Assert.AreEqual(true, Value(3, "Loop"));

                var entity = (Entity)RuntimeHelpers.GetUninitializedObject(typeof(Entity));
                var renderable = (Renderable)RuntimeHelpers.GetUninitializedObject(typeof(Renderable));
                var model = new RenderAsModel(entity, renderable) { AnimatedModel = new StiffAnimatedModel() };
                entity.Renderable = renderable;
                renderable.RenderAsModel = model;
                var apply = typeof(DebugMonitorMod).GetMethod("ApplyPreview", flags)!;
                apply.Invoke(null, new[] { queued[2], entity });
                Assert.IsNull(model.DebugYaw, "a command for a previously selected entity is refused");
                typeof(DebugMonitorMod).GetField("watchedId", flags)!.SetValue(null, 12L);
                apply.Invoke(null, new[] { queued[2], entity });
                Assert.AreEqual(MathHelper.PiOver2, model.DebugYaw!.Value, 0.0001f);
                Assert.AreEqual(MathHelper.ToRadians(-20f), model.DebugPitch, 0.0001f);
                Assert.AreEqual(MathHelper.ToRadians(30f), model.DebugRoll, 0.0001f);
                Assert.AreEqual(1.5f, model.DebugScale);
            }
            finally
            {
                DebugMonitorMod.StopServer();
            }
        }
    }
}
