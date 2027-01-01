using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx;
using IndustrialHeim.Bifrost;
using UnityEngine;

// Lab only. Builds test fixtures in a disposable world. Never distribute.
[BepInPlugin("tech.gchar.bifrost.lab","Bifrost Lab","0.2.0")]
[BepInDependency("tech.gchar.industrialheim.bifrost")]
public class Probe : BaseUnityPlugin
{
    const string Prefix = "ih_bifrost_";
    bool started;
    ZDO target, origin, coal, eyes;
    float until;
    static Inventory Read(ZDO z)
    {
        var inv = new Inventory("test", null, 8, 4);
        var bytes = z.GetByteArray(ZDOVars.s_items, null);
        if (bytes != null) inv.Load(new ZPackage(bytes));
        return inv;
    }

    static int Count(ZDO z) => Read(z).GetAllItems().Sum(i => i.m_stack);

    static void Fill(ZDO z, string name, int count)
    {
        var inv = new Inventory("test", null, 2, 1);
        var prefab = ObjectDB.instance.GetItemPrefab(name);
        var item = prefab.GetComponent<ItemDrop>().m_itemData.Clone();
        item.m_dropPrefab = prefab;
        item.m_stack = count;
        inv.AddItem(item);
        var pkg = new ZPackage();
        inv.Save(pkg);
        z.Set(ZDOVars.s_items, pkg.GetArray());
    }

    void Check(bool value, string name)
    {
        if (!value) throw new Exception(name);
        Logger.LogInfo("PASS " + name);
    }

    static ZDO Remote(string suffix, int x)
    {
        var z = ZDOMan.instance.CreateNewZDO(new Vector3(x, 100, 2000),
            (Prefix + suffix).GetStableHashCode());
        z.SetPrefab((Prefix + suffix).GetStableHashCode());
        z.Persistent = true;
        z.SetOwner(0);
        return z;
    }

    void Init()
    {
        var scene = ZNetScene.instance;
        const string marker = "/lab/bifrost-reload-check";
        if (System.IO.File.Exists(marker))
        {
            string prior = System.IO.File.ReadAllText(marker);
            ZDO ByName(string kind)
            {
                var results = new List<ZDO>();
                int index = 0;
                while (!ZDOMan.instance.GetAllZDOsWithPrefabIterative(Prefix + kind, results, ref index)) {}
                return results.First(z => z.GetString(Prefix+"id", "") == prior ||
                    z.GetString(Prefix+"id", "") == prior+"s" || z.GetString(Prefix+"parent", "") == prior);
            }
            var old = ByName("receiver");
            Check(Count(old)==10 && Count(ByName("sender"))==2 && Count(ByName("coal"))==4 &&
                Count(ByName("eyes"))==2 && old.GetString(Prefix+"last","")==prior+"s",
                "saved inventories and cursor after restart");
            var oldSender = ByName("sender");
            old.Set(Prefix+"full", false);
            old.Set(Prefix+"coal", ZDOID.None);
            old.Set(Prefix+"eyes", ZDOID.None);
            var resume = typeof(Plugin).Assembly.GetType("IndustrialHeim.Bifrost.Delivery")
                .GetMethod("Try",BindingFlags.Static|BindingFlags.NonPublic);
            resume.Invoke(null, new object[] {old,new[] {oldSender},10,2,1,null});
            Check(Count(old)==12 && Count(oldSender)==0 && Count(ByName("coal"))==2 &&
                Count(ByName("eyes"))==1, "resolve fuel pods by persistent key and resume");
            System.IO.File.Delete(marker);
        }
        foreach (var name in new[] {"sender","receiver","coal","eyes"})
            Check(scene.GetPrefab(Prefix + name), "prefab " + name);
        var live = Instantiate(scene.GetPrefab(Prefix + "receiver"),new Vector3(0,200,0),Quaternion.identity);
        var ports = live.GetComponent<FuelPorts>();
        ports.OnPlaced();
        var root = live.GetComponent<ZNetView>().GetZDO();
        var pods = new[] {"coal","eyes"}.Select(n => ZDOMan.instance.GetZDO(root.GetZDOID(Prefix + n))).ToArray();
        Check(pods.All(z => z != null) && live.GetComponentsInChildren<ControlPanel>().Length == 2,
            "live ports and controls");
        var link = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("ConveyorBelts.Link"))
            .FirstOrDefault(t => t != null);
        if (link != null)
        {
            var belt = Instantiate(scene.GetPrefab("piece_conveyorlink_narrow"),
                new Vector3(20,200,0),Quaternion.identity);
            var feed = link.GetMethod("FeedChest", BindingFlags.Instance | BindingFlags.NonPublic);
            int Insert(string fuel)
            {
                var pf = ObjectDB.instance.GetItemPrefab(fuel);
                var unit = pf.GetComponent<ItemDrop>().m_itemData.Clone();
                unit.m_dropPrefab = pf;
                unit.m_stack = 1;
                return (int)feed.Invoke(belt.GetComponent(link), new object[] {
                    scene.FindInstance(pods[0]).GetComponent<Container>(),unit,1,ZDOID.None });
            }
            Check(Insert("GreydwarfEye")==0 && Count(pods[0])==0, "belt rejects wrong fuel");
            Check(Insert("Coal")==1 && Count(pods[0])==1, "belt loads coal");
            scene.Destroy(belt);
        }
        else Logger.LogInfo("No Conveyor Belts installed");
        var send = Instantiate(scene.GetPrefab(Prefix + "sender"),new Vector3(0,200,10),Quaternion.identity);
        var from = send.GetComponent<ZNetView>().GetZDO();
        var method = typeof(Plugin).Assembly.GetType("IndustrialHeim.Bifrost.Delivery")
            .GetMethod("Try",BindingFlags.Static|BindingFlags.NonPublic);
        string Run(Action<int> fault = null) => (string)method.Invoke(null,
            new object[] {root,new[] {from},10,2,1,fault});
        Fill(from, "IronScrap", 14);
        Fill(pods[0], "Coal", 10);
        Fill(pods[1], "GreydwarfEye", 5);
        for (int step = 1; step <= 4; step++)
        {
            bool caught = false;
            try { Run(n => { if (n == step) throw new Exception("injected"); }); }
            catch (TargetInvocationException e) when (e.InnerException.Message == "injected") { caught = true; }
            Check(caught && Count(from)==14 && Count(root)==0 && Count(pods[0])==10 && Count(pods[1])==5,
                "rollback after write " + step);
        }
        Logger.LogInfo(Run());
        Check(Count(from)==4 && Count(root)==10 && Count(pods[0])==8 && Count(pods[1])==4 &&
            live.GetComponent<Container>().GetInventory().GetAllItems().Single().m_stack==10, "live shipment");
        Run();
        Check(Count(root)==10 && Count(pods[0])==8, "full loads only");
        root.Set(Prefix+"full",false);
        Run();
        Check(Count(root)==14 && Count(from)==0 && Count(pods[1])==3,"partial shipment");
        Fill(from,"TinOre",10);
        Fill(pods[1],"Wood",1);
        Run();
        Check(Count(from)==10 && Count(root)==14 && Count(pods[0])==6, "no fuel, no charge");
        Fill(pods[1],"GreydwarfEye",3);
        Fill(from,"TinOre",10);
        var packed = new Inventory("full",null,8,4);
        for(int i=0;i<32;i++)
        {
            var pf = ObjectDB.instance.GetItemPrefab("Stone");
            var unit=pf.GetComponent<ItemDrop>().m_itemData.Clone();
            unit.m_dropPrefab=pf;
            unit.m_stack=unit.m_shared.m_maxStackSize;
            packed.AddItem(unit);
        }
        var bytes = new ZPackage();
        packed.Save(bytes);
        root.Set(ZDOVars.s_items,bytes.GetArray());
        Run();
        Check(Count(from)==10 && Count(pods[0])==6 && Count(pods[1])==3, "no space, no charge");
        foreach (var z in pods) scene.Destroy(scene.FindInstance(z).gameObject);
        scene.Destroy(live);
        scene.Destroy(send);
        target=Remote("receiver",2000);
        origin=Remote("sender",-2000);
        coal=Remote("coal",2001);
        eyes=Remote("eyes",1999);
        target.Set(Prefix+"coal",coal.m_uid);
        target.Set(Prefix+"eyes",eyes.m_uid);
        var channel=Guid.NewGuid().ToString("N");
        coal.Set(Prefix+"parent",channel);
        eyes.Set(Prefix+"parent",channel);
        target.Set(Prefix+"id",channel);
        origin.Set(Prefix+"id",channel+"s");
        origin.Set(Prefix+"channel",channel);
        target.Set(Prefix+"channel",channel);
        Fill(origin,"CopperOre",12);
        Fill(coal,"Coal",6);
        Fill(eyes,"GreydwarfEye",3);
        until=Time.time+50;
        Logger.LogInfo("Awaiting scheduler");
    }

    void Update()
    {
        if (!System.IO.File.Exists("/lab/allow-bifrost-test") || !ZNetScene.instance ||
            !ObjectDB.instance || !ZNet.instance || !ZNet.instance.IsServer() || Time.time<35) return;
        try
        {
            if (!started) { started=true; Init(); }
            if (until<=0 || (Count(target)==0 && Time.time<until)) return;
            until=0;
            Logger.LogInfo("Status: "+target.GetString(Prefix+"status","none"));
            Check(!ZNetScene.instance.FindInstance(target) && !ZNetScene.instance.FindInstance(origin) &&
                Count(target)==10 && Count(origin)==2 && Count(coal)==4 && Count(eyes)==2, "unloaded scheduler");
            System.IO.File.WriteAllText("/lab/bifrost-reload-check",target.GetString(Prefix+"id",""));
            Logger.LogInfo("BIFROST OK");
        }
        catch(Exception ex) { until=0; Logger.LogError(ex); }
    }
}
