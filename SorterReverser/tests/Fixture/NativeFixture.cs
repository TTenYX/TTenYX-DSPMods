using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using SorterReverser.Game;
using UnityEngine;

namespace SorterReverser.Tests;

internal sealed class NativeFixture
{
    internal const int S = 1, A = 2, B = 3, Parallel = 4, SamePath = 5;
    internal const int ASlot = 2, BSlot = 9;
    internal const short Iron = 1101, Copper = 1104;
    internal const int BeltSample = 26, OtherSample = 54, BeltOffset = -3;
    internal readonly PlanetFactory Factory;
    internal readonly PrefabDesc BoxModel = Blank<PrefabDesc>();
    internal readonly PrefabDesc MachineModel = Blank<PrefabDesc>();
    internal readonly Vector3 BoxPosition = new Vector3(0f, 200f, 0f);
    internal readonly Vector3 BeltPosition = new Vector3(0f, 200.35f, 2f);
    // Independent unflipped slot frames; the belt's differs in both vertical tilt and yaw.
    internal readonly Quaternion BoxRotation = Quaternion.identity;
    internal readonly Quaternion BeltRotation = new Quaternion(0f, 0.9961947f, 0.08715574f, 0f);

    internal FactorySystem System => Factory.factorySystem;
    internal ref InserterComponent Sorter => ref System.inserterPool[1];
    internal ref InserterPose Pose => ref System.inserterPosePool[1];
    internal ref EntityData Entity => ref Factory.entityPool[S];
    internal CargoPath Path => Factory.cargoTraffic.pathPool[1];
    internal CargoPath OtherPath => Factory.cargoTraffic.pathPool[2];
    internal StorageComponent Box => Factory.factoryStorage.storagePool[1];

    internal NativeFixture(bool reversed = false, bool boxPair = false, bool machine = false, bool beltPair = false)
    {
        Factory = Blank<PlanetFactory>();
        PlanetData planet = Blank<PlanetData>();
        planet.factory = Factory;
        SetProperty(Factory, nameof(PlanetFactory.planet), planet);
        Factory.factorySystem = Blank<FactorySystem>();
        System.factory = Factory;
        System.planet = planet;
        System.inserterPool = new InserterComponent[3];
        System.inserterPosePool = new InserterPose[3];
        System.inserterCursor = 2;
        System.assemblerPool = new AssemblerComponent[2];
        Factory.entityPool = new EntityData[8];
        Factory.entityConnPool = new int[Factory.entityPool.Length * 16];
        Factory.entityNeeds = new int[Factory.entityPool.Length][];
        Factory.entityMutexs = new Mutex[Factory.entityPool.Length];
        Factory.entityAnimPool = new AnimData[Factory.entityPool.Length];
        Factory.entitySignPool = new SignData[Factory.entityPool.Length];
        for (int i = 1; i < Factory.entityPool.Length; i++)
            Factory.entityMutexs[i] = new Mutex();

        // Avoid all resource/Unity initialization that the native constructors normally perform.
        // Each storage grid has a known item and stack size, so transfers don't touch LDB or globals.
        Factory.factoryStorage = Blank<FactoryStorage>();
        Factory.factoryStorage.storagePool = new[] { null!, NewStorage(A), NewStorage(B) };
        BoxModel.isStorage = true;
        BoxModel.slotPoses = new Pose[12];
        MachineModel.isAssembler = true;
        MachineModel.slotPoses = new Pose[12];
        for (int i = 0; i < 12; i++)
        {
            BoxModel.slotPoses[i] = new Pose(new Vector3(i * 0.05f, 0f, 0f), Quaternion.identity);
            MachineModel.slotPoses[i] = BoxModel.slotPoses[i];
        }

        var cargo = Blank<CargoContainer>();
        cargo.cargoPool = new Cargo[64];
        SetField(cargo, "poolCapacity", 64);
        SetField(cargo, "recycleIds", new int[64]);
        Factory.cargoTraffic = new CargoTraffic { container = cargo, pathCursor = 3, pathPool = new CargoPath[3], beltPool = new BeltComponent[6] };
        Factory.cargoTraffic.pathPool[1] = MakePath(cargo, 1, 0f);
        Factory.cargoTraffic.pathPool[2] = MakePath(cargo, 2, 0.6f);
        MakeBelt(2, Parallel, OtherPath, 20, 24, 9);
        MakeBelt(3, SamePath, Path, 44, 24, 10);
        MakeBelt(1, B, Path, 20, 24, 9);
        // Another native connection occupies a different port on the very same entity.
        Factory.entityPool[6] = new EntityData { id = 6, inserterId = 2 };
        Factory.WriteObjectConn(6, 0, true, B, 5);

        Factory.entityPool[A] = new EntityData { id = A, storageId = 1, modelIndex = 1, pos = BoxPosition };
        if (beltPair)
        {
            MakeBelt(4, A, OtherPath, 44, 24, 10);
            Factory.entityPool[A].storageId = 0;
        }
        if (boxPair)
        {
            Factory.entityPool[B].beltId = 0;
            Factory.entityPool[B].storageId = 2;
            Factory.entityPool[B].modelIndex = 1;
        }
        if (machine)
        {
            Factory.entityPool[A].storageId = 0;
            Factory.entityPool[A].assemblerId = 1;
            Factory.entityPool[A].modelIndex = 2;
            System.assemblerPool[1] = new AssemblerComponent
            {
                id = 1, entityId = A, recipeExecuteData = new RecipeExecuteData(new[] { (int)Iron }, new[] { 1 },
                    new[] { (int)Copper }, new[] { 1 }, 60000, 60000, false),
                produced = new int[1], served = new int[1], incServed = new int[1]
            };
            Factory.entityNeeds[A] = new[] { (int)Iron, 0, 0, 0, 0, 0 };
        }

        Entity = new EntityData { id = S, inserterId = 1, protoId = 2011 };
        Sorter = new InserterComponent { id = 1, entityId = S, grade = 1, stt = 40000, stackInput = 1, stackOutput = 1, filter = Iron };
        // Build each orientation separately with native WriteObjectConn and native target setters.
        int pick = reversed ? B : A, insert = reversed ? A : B;
        int aSlot = beltPair ? 7 : ASlot;
        Factory.WriteObjectConn(S, 1, false, pick, pick == A ? aSlot : BSlot);
        Factory.WriteObjectConn(S, 0, true, insert, insert == A ? aSlot : BSlot);
        System.SetInserterInsertTarget(1, insert, Offset(insert));
        System.SetInserterPickTarget(1, pick, Offset(pick));
        Entity.pos = reversed ? BeltPosition : BoxPosition;
        // Explicit, independent fixture components for raw endpoint roles (not Plan's formula).
        Entity.rot = reversed ? BeltRotation : BoxRotation;
        Pose.pos2 = reversed ? BoxPosition : BeltPosition;
        Pose.rot2 = reversed ? new Quaternion(0f, 1f, 0f, 0f) : new Quaternion(-0.08715574f, 0f, 0f, -0.9961947f);
        Entity.alt = Entity.pos.magnitude;
        Entity.simpleHash.InitHashBits(Entity.pos.x, Entity.pos.y, Entity.pos.z);
    }

    internal PrefabDesc? Model(int index) => index == 1 ? BoxModel : index == 2 ? MachineModel : null;

    internal DetachedReversal Prepare(bool discardHeldCargo = false)
    {
        if (!DetachedReversal.TryPrepare(Factory, S, Model, out var result, out string reason, discardHeldCargo) || result is null)
            throw new InvalidOperationException(reason);
        return result;
    }

    internal void Step(int ticks = 1)
    {
        for (int i = 0; i < ticks; i++)
        {
            if (Sorter.bidirectional) Sorter.InternalUpdate_Bidirectional(Factory, Factory.entityNeeds, Factory.entityAnimPool, 1f, false);
            else Sorter.InternalUpdate(Factory, Factory.entityNeeds, Factory.entityAnimPool, 1f);
        }
    }

    internal void FeedBelt(byte count, byte inc) => Path.InsertItemDirect(BeltSample, Iron, count, inc);
    internal static (int, int, int) ReadCargo(CargoPath path, int center)
    {
        int i = center;
        if (path.buffer[i] != 250) return (0, 0, 0);
        int cargoId = path.buffer[i + 1] - 1 + (path.buffer[i + 2] - 1) * 100 +
            (path.buffer[i + 3] - 1) * 10000 + (path.buffer[i + 4] - 1) * 1000000;
        Cargo cargo = path.cargoContainer.cargoPool[cargoId];
        return (cargo.item, cargo.stack, cargo.inc);
    }

    internal byte[] SerializedState()
    {
        using var s = new MemoryStream();
        using var w = new BinaryWriter(s);
        Sorter.Export(w);
        Pose.Export(w);
        return s.ToArray();
    }

    private int Offset(int entity) => entity == B && Factory.entityPool[B].beltId > 0 ? BeltOffset :
        entity == A && Factory.entityPool[A].beltId > 0 ? 1 : 0;

    private void MakeBelt(int belt, int entity, CargoPath path, int start, int length, int pivot)
    {
        Factory.entityPool[entity] = new EntityData { id = entity, beltId = belt, modelIndex = 3 };
        Factory.cargoTraffic.beltPool[belt] = new BeltComponent { id = belt, entityId = entity, speed = 1 };
        Factory.cargoTraffic.beltPool[belt].SetSegment(path.id, start, pivot, length);
        path.belts.Add(belt);
    }

    private static CargoPath MakePath(CargoContainer cargo, int id, float x)
    {
        var p = new CargoPath(cargo) { id = id };
        SetField(p, "bufferLength", 80);
        for (int i = 0; i < 80; i++)
        {
            p.pointPos[i] = new Vector3(x, 200.5f + i * 0.005f, i * 0.075f);
            p.pointRot[i] = Quaternion.identity;
        }
        return p;
    }

    private static StorageComponent NewStorage(int entity)
    {
        var box = Blank<StorageComponent>();
        box.id = entity - 1;
        box.entityId = entity;
        box.size = 1;
        box.bottom = box.top = box.id;
        box.bottomStorage = box.topStorage = box;
        box.grids = new[] { new StorageComponent.GRID { itemId = Iron, filter = Iron, stackSize = 100 } };
        box.lastEmptyItem = box.lastFullItem = -1;
        return box;
    }

    internal static T Blank<T>() where T : class
#if NET8_0_OR_GREATER
        => (T)global::System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(T));
#else
        => (T)FormatterServices.GetUninitializedObject(typeof(T));
#endif
    private static void SetField(object o, string name, object value)
        => (o.GetType().GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw new MissingFieldException(o.GetType().Name, name)).SetValue(o, value);
    private static void SetProperty(object o, string name, object value)
        => (o.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance)?.GetSetMethod(true)
            ?? throw new MissingMethodException(o.GetType().Name, name)).Invoke(o, new[] { value });
}
