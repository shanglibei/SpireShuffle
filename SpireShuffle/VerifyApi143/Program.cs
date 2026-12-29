using Mono.Cecil;

// Read metadata only. Never execute a downloaded reference assembly or a mod.
// Usage: VerifyApi <staged mods folder> <directory containing sts2.dll> [...]
if (args.Length < 2) return 2;
int failed = 0;
foreach (string directory in args.Skip(1))
{
    using var resolver = new DefaultAssemblyResolver();
    resolver.AddSearchDirectory(Path.GetFullPath(directory));
    resolver.AddSearchDirectory(Path.GetDirectoryName(typeof(string).Assembly.Location)!);
    var options = new ReaderParameters { AssemblyResolver = resolver };
    var identity = System.Reflection.AssemblyName.GetAssemblyName(Path.Combine(directory, "sts2.dll"));
    var game = resolver.Resolve(AssemblyNameReference.Parse(identity.FullName));
    if (!Path.GetFullPath(game.MainModule.FileName).Equals(Path.GetFullPath(Path.Combine(directory, "sts2.dll")),
        StringComparison.OrdinalIgnoreCase)) throw new IOException("unexpected assembly resolver path");
    var errors = new List<string>();
    TypeDefinition? Api(string name) => game.MainModule.GetType("MegaCrit.Sts2.Core." + name);
    void Check(bool ok, string reason) { if (!ok) errors.Add(reason); }
    var icon = Api("Nodes.CommonUi.NBlitzTopBarMapPoint");
    var pet = Api("Models.Relics.Wuppy");
    var merchant = Api("Entities.Merchant.MerchantInventory")!;
    bool modern = merchant.Methods.Any(m => m.Name == "GetDefaultRelicEntries");
    bool storage = Api("Modding.ModStorage") != null;
    int types = 0, calls = 0, hooks = 0, fields = 0, optional = 0;
    if (storage)
    {
        var backend = Api("Modding.ModStorage")!;
        foreach (var name in new[] { "For", "ReadModFolderText", "ModFolderFileExists" })
            Check(backend.Methods.Any(m => m.IsPublic && m.Name == name && m.IsStatic == (name == "For") &&
                m.Parameters.Count == 1 && m.Parameters[0].ParameterType.FullName == "System.String"), "config API " + name);
    }
    // Reflection bridges for old and new signatures.
    var preset = Api("Rewards.RelicReward")!;
    Check(preset.Methods.Any(m => m.IsPublic && m.IsConstructor &&
        string.Join(",", m.Parameters.Select(p => p.ParameterType.Name)) is "RelicModel,Player" or "RelicModel,Player,Rng"),
        "populated reward constructor");
    foreach (var key in new[] { "IconName", "IconPath", "OutlinePath" })
        Check(Api("Nodes.Screens.Map.NNormalMapPoint")!.Methods.Any(m => m.Name == key && m.IsStatic &&
            m.Parameters.Count == 1 && m.ReturnType.FullName == "System.String"), "map icon " + key);
    if (pet != null)
    {
        Check(pet.Fields.Any(f => f.Name == "strongHp" && f.IsStatic && f.IsPublic), "pet life");
        Check(pet.Properties.Count(p => (p.Name == "MaxHp" || p.Name == "CurrentHp") && p.SetMethod != null) == 2,
            "pet health setters");
    }

    using var mod = AssemblyDefinition.ReadAssembly(Path.Combine(args[0], "SpireShuffle", "SpireShuffle.dll"), options);
    var module = mod.MainModule;
    foreach (var tr in module.GetTypeReferences().Where(t => t.Scope.Name == "sts2"))
    {
        ++types;
        Check(tr.Resolve() != null, "type " + tr.FullName);
    }
    foreach (var mr in module.GetMemberReferences().Where(m => m.DeclaringType.Scope.Name == "sts2"))
    {
        ++calls;
        var target = mr.Resolve();
        Check(target != null, "binding " + mr.FullName);
        if (target is MethodDefinition method) Check(method.IsPublic, "access " + mr.FullName);
        if (target is FieldDefinition field) Check(field.IsPublic, "access " + mr.FullName);
    }
    foreach (var (type, handler, ctor) in PatchTargets(module))
    {
        if (((type.Name is "BlitzMarker" or "BlitzCards") && icon == null) ||
            (type.Name == "RestingPet" && pet == null) ||
            (type.Name == "LegacyShopRelics" && modern) || (type.Name == "ShopRelics" && !modern))
        {
            ++optional;
            continue;
        }
        TypeDefinition? targetType;
        string member;
        string[]? argNames = null;
        switch (type.Name)
        {
            case "RelicOffers":
                // The same instance-only postfix runs on Populate and on
                // every constructor accepting a specific relic.
                targetType = preset;
                member = "Populate";
                argNames = [];
                var ctors = preset.Methods.Where(m => m.IsConstructor && !m.IsStatic &&
                    m.Parameters.Any(p => p.ParameterType.FullName == "MegaCrit.Sts2.Core.Models.RelicModel")).ToArray();
                Check(ctors.Length > 0, "missing relic offer constructors");
                hooks += ctors.Length;
                break;
            case "TreasurePreview":
                targetType = Api("Nodes.Screens.TreasureRoomRelic.NTreasureRoomRelicHolder");
                member = "Initialize";
                argNames = ["MegaCrit.Sts2.Core.Models.RelicModel", "MegaCrit.Sts2.Core.Runs.IRunState"];
                break;
            case "JsonMetadata":
                targetType = Api("Saves.MegaCritSerializerContext");
                member = type.DeclaringType.Name switch
                {
                    "PotionPersistence" => "Create_SerializablePotion",
                    "ItemRewardPersistence" => "Create_SerializableReward",
                    _ => throw new InvalidDataException(type.FullName)
                };
                argNames = ["System.Text.Json.JsonSerializerOptions"];
                break;
            case "BlitzMarker":
                targetType = icon;
                member = "UpdateIcon";
                Check(icon!.Properties.Any(p => p.Name == "Point" && p.GetMethod?.IsPublic == true), "Blitz icon point");
                break;
            case "RestingPet": targetType = pet; member = "AfterObtained"; break;
            case "TurnEnergy":
                // Some stripped public reference sets omit private async
                // machines. Check the named source method and the player
                // field, then test actual grant sites on the local build.
                targetType = Api("Combat.CombatManager");
                member = "SetupPlayerTurn";
                Check(Api("Entities.Players.PlayerCombatState")?.Fields.Count(f => !f.IsStatic &&
                    f.FieldType.Name == "Player") == 1, "turn energy owner");
                break;
            case "ReducedNumbers":
                foreach (string model in new[] { "MyShinies", "TheHangedMan", "Friendship" })
                {
                    var reduced = Api("Models.Cards." + model);
                    if (reduced == null) { optional++; continue; }
                    Check(reduced.Methods.Count(m => m.Name == "OnUpgrade" && !m.HasParameters &&
                        m.ReturnType.FullName == "System.Void") == 1, "upgrade reduction " + model);
                    ++hooks;
                }
                Check(Api("Models.CardModel")?.Properties.Any(p => p.Name == "BaseStarCost" &&
                      p.PropertyType.FullName == "System.Int32" && p.SetMethod != null) == true,
                    "mutable card star cost");
                continue;
            case "ChosenStatus":
                int choices = 0;
                foreach (string model in new[]{"Amnesia","Disintegration","MindRot","Sloth","WasteAway"})
                {
                    var onChoice = Api("Models.Cards." + model)?.Methods.SingleOrDefault(m => m.Name == "OnChosen" && m.Parameters.Count == 0);
                    if (onChoice?.ReturnType.FullName == "System.Threading.Tasks.Task") ++choices;
                }
                Check(choices > 0, "status choice targets");
                hooks += choices;
                continue;
            case "BenefitText":
                targetType = Api("Models.CardModel");
                member = "GetDescriptionForPile";
                argNames = targetType?.Methods.SingleOrDefault(m=>m.Name==member && m.Parameters.Count==3)?
                    .Parameters.Select(p=>p.ParameterType.FullName).ToArray();
                Check(argNames != null, "card body description");
                break;
            case "EnergyForecast":
                targetType = Api("Nodes.Combat.NEnergyCounter");
                member = "RefreshLabel";
                argNames = [];
                Check(targetType?.Fields.Count(f => !f.IsStatic && f.FieldType.Name == "Player") == 1,
                    "energy display owner");
                break;
            case "JoinSession":
                targetType = Api("Multiplayer.Game.Lobby.StartRunLobby");
                member = ".ctor";
                argNames = targetType!.Methods.Where(m => m.IsConstructor && m.IsPublic)
                    .Select(m => m.Parameters.Select(p => p.ParameterType.FullName).ToArray())
                    .FirstOrDefault(names => string.Join(",", names.Select(n => n.Split('.').Last())) is
                        "GameMode,Boolean,INetGameService,IStartRunLobbyListener,Int32" or
                        "GameMode,INetGameService,IStartRunLobbyListener,Int32");
                Check(argNames != null, "lobby constructor");
                break;
            default:
                if (ctor.Count < 2) { errors.Add("unverified dynamic patch " + type.Name); continue; }
                targetType = ((TypeReference)ctor[0].Value).Resolve();
                member = (string)ctor[1].Value;
                if (ctor.Count > 2)
                {
                    if (ctor[2].Type.Name == "MethodType")
                    {
                        // Harmony MethodType.Getter = 1, MethodType.Setter = 2.
                        member = Convert.ToInt32(ctor[2].Value) switch
                        {
                            1 => "get_" + member,
                            2 => "set_" + member,
                            _ => throw new InvalidDataException(type.FullName + " unknown accessor")
                        };
                    }
                    else argNames = ((CustomAttributeArgument[])ctor[2].Value)
                        .Select(x => ((TypeReference)x.Value).FullName).ToArray();
                }
                break;
        }
        if (targetType == null) { errors.Add("missing target " + type.Name); continue; }
        var found = targetType.Methods.Where(m => m.Name == member && (argNames == null ||
            m.Parameters.Select(p => p.ParameterType.FullName).SequenceEqual(argNames))).ToArray();
        if (found.Length != 1) { errors.Add(type.Name + " " + member + " matches=" + found.Length); continue; }
        var original = found[0];
        ++hooks;
        var handlers = type.Methods.Where(m => (handler == null || m == handler) &&
            m.CustomAttributes.Any(a => a.AttributeType.Name is "HarmonyPrefix" or "HarmonyPostfix" or "HarmonyFinalizer"));
        foreach (var input in handlers.SelectMany(m => m.Parameters))
        {
            var name = input.Name;
            string? required = null;
            if (name.StartsWith("___"))
            {
                var parent = targetType;
                FieldDefinition? f = null;
                while (parent != null && f == null)
                {
                    f = parent.Fields.FirstOrDefault(x => x.Name == name[3..]);
                    if (f == null) parent = parent.BaseType?.Scope.Name is "sts2" or "sts2.dll" ? parent.BaseType.Resolve() : null;
                }
                ++fields;
                Check(f != null, type.Name + " field " + name);
                required = f?.FieldType.FullName;
            }
            else if (name == "__result")
            {
                required = original.ReturnType.FullName;
                if (type.Name == "JsonMetadata")
                {
                    Check(required == "System.Text.Json.Serialization.Metadata.JsonTypeInfo`1<MegaCrit.Sts2.Core.Saves.Runs." +
                        member["Create_".Length..] + ">", "JSON metadata " + member);
                    required = "System.Text.Json.Serialization.Metadata.JsonTypeInfo";
                }
            }
            else if (name == "__instance") Check(!original.IsStatic, type.Name + " instance");
            else if (name.StartsWith("__") && int.TryParse(name[2..], out int index))
            {
                Check(index < original.Parameters.Count, type.Name + " parameter " + name);
                if (index < original.Parameters.Count) required = original.Parameters[index].ParameterType.FullName;
            }
            if (required != null)
            {
                string actual = input.ParameterType.FullName.TrimEnd('&');
                Check(actual == required.TrimEnd('&'), type.Name + "." + name + " " + actual + " vs " + required);
            }
        }
    }
    foreach (string reason in errors) Console.WriteLine("CHECK " + reason);
    Console.WriteLine($"API {(errors.Count == 0 ? "PASS" : "FAIL")} {Path.GetFileName(directory)} types={types} members={calls} hooks={hooks} fields={fields} optional={optional} storage={storage} errors={errors.Count}");
    failed += errors.Count;
}
return failed == 0 ? 0 : 1;

// Harmony combines the declaring type on a nested patch class with the
// method name on each handler. Other patches supply both on the handler.
static IEnumerable<(TypeDefinition, MethodDefinition?, IReadOnlyList<CustomAttributeArgument>)> PatchTargets(
    ModuleDefinition module)
{
    const string patch = "HarmonyLib.HarmonyPatch";
    foreach (var type in module.GetTypes())
    {
        var declaration = type.CustomAttributes.SingleOrDefault(a => a.AttributeType.FullName == patch);
        if (declaration == null) continue;
        var common = declaration.ConstructorArguments.ToArray();
        bool separate = false;
        foreach (var handler in type.Methods)
        foreach (var method in handler.CustomAttributes.Where(a => a.AttributeType.FullName == patch))
        {
            separate = true;
            yield return (type, handler, common.Concat(method.ConstructorArguments).ToArray());
        }
        if (!separate) yield return (type, null, common);
    }
}
