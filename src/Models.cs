using FuelType = BetterFuelsApi.FuelGroup.FuelType;
using System;
using System.Collections.Generic;
using UnityEngine;
using Object=UnityEngine.Object;

namespace BetterFuelsApi
{
    internal static class Models
    {
        static readonly Dictionary<string,AssetBundle> Bundles=new Dictionary<string,AssetBundle>();
        internal static bool Protected(Transform branch,StopContext c)
        {
            var p=c.Station.pitstop;
            var m=c.Terminal;
            return c.Station.transform.IsChildOf(branch)||p.transform.IsChildOf(branch)||p.selectorKnob.transform.IsChildOf(branch)
                ||p.manualServiceText.transform.IsChildOf(branch)||p.locoInRangeText.transform.IsChildOf(branch)
                ||p.selectedCarText.transform.IsChildOf(branch)||p.locoInPitStopServiceAllowedLamp.transform.IsChildOf(branch)
                ||p.locoInPitStopServiceForbidenLamp.transform.IsChildOf(branch)||m.transform.IsChildOf(branch)
                ||m.indicator.transform.IsChildOf(branch)||m.lamp.transform.IsChildOf(branch)
                ||m.resourceTypeText.transform.IsChildOf(branch)||c.Register.transform.IsChildOf(branch)
                ||c.Register.buyButtonGO.transform.IsChildOf(branch)||c.Register.cancelButtonGO.transform.IsChildOf(branch)
                ||c.Register.totalText.transform.IsChildOf(branch)||c.Register.cashText.transform.IsChildOf(branch)
                ||(m.resourceHose && m.resourceHose.transform.IsChildOf(branch))
                ||(m.receiverRaycastOrigin && m.receiverRaycastOrigin.IsChildOf(branch));
        }
        internal static void HideBranch(Transform part,StopContext c,Transform root)
        {
            if (!part || !part.IsChildOf(root) || Protected(part,c)) return;
            while(part.parent && part.parent!=root && !Protected(part.parent,c) &&
                !part.parent.GetComponentInChildren<LocoResourceModule>(true)) part=part.parent;
            part.gameObject.SetActive(false);
        }
        internal static void Detach(LocoResourceModule m,StopContext c,Transform root)
        {
            var hose=m.resourceHose;
            var ray=m.receiverRaycastOrigin;
            m.resourceHose=null;m.receiverRaycastOrigin=null;m.receiverRaycastLength=0;m.bothChecksRequired=false;
            if(hose)HideBranch(hose.transform,c,root);
            if(ray)HideBranch(ray,c,root);
            m.plugFlowingEffects=m.plugStartFlowEffects=m.plugStopFlowEffects=null;
            m.raycastFlowingEffects=m.raycastStartFlowEffects=m.raycastStopFlowEffects=null;
            m.plugConnectionAudioLayered=m.raycastConnectionAudioLayered=m.flowAudioLayered=null;
        }
        internal static void Install(StopContext c,Transform root)
        {
            var s=c.Definition;
            var m=c.Terminal;
            if(s.Equipment!="stock") Detach(m,c,root);
            var mount=new GameObject("Equipment").transform;
            mount.SetParent(root,false);
            var pit=c.Station.pitstop.transform;
            mount.position=pit.position+pit.rotation*Locations.V(s.ModelOffset);
            mount.rotation=pit.rotation*Quaternion.Euler(Locations.V(s.ModelRotation));
            mount.localScale=Vector3.one*s.Scale;
            c.Mount=mount;
            if(s.HasModel)
            {
                if(s.Factory!=null) c.Model=Api.Models[s.Factory](c);
                else
                {
                    var path=Rules.AssetPath(s.Folder,s.Bundle);
                    if (!Bundles.TryGetValue(path,out var bundle)||!bundle)
                    {
                        bundle=AssetBundle.LoadFromFile(path);
                        if(!bundle)throw new Exception("Cannot open "+path);
                        Bundles[path]=bundle;
                    }
                    var prefab=bundle.LoadAsset<GameObject>(s.Prefab);
                    if(!prefab)throw new Exception("Prefab missing: "+s.Prefab);
                    c.Model=Object.Instantiate(prefab,mount,false);
                }
                if(!c.Model || !c.Model.transform.IsChildOf(mount)) throw new Exception("Factory must create model below Mount");
                c.Model.SetActive(true);
                if(s.FlowObject!=null)
                {
                    var fx=c.Model.transform.Find(s.FlowObject);
                    if(!fx)throw new Exception("FlowObject missing: "+s.FlowObject);
                    fx.gameObject.SetActive(false);
                    m.FillStarted+=()=>fx.gameObject.SetActive(true);
                    m.FillStopped+=()=>fx.gameObject.SetActive(false);
                }
                if(s.Equipment=="ray")
                {
                    m.receiverRaycastOrigin=c.Model.transform.Find(s.RayOrigin);
                    if(!m.receiverRaycastOrigin)throw new Exception("Missing outlet "+s.RayOrigin);
                    m.receiverRaycastLength=s.RayLength;
                }
                if(s.Equipment=="plug")
                {
                    m.resourceHose=c.Model.GetComponentInChildren<PluggableObject>(true);
                    if(!m.resourceHose)throw new Exception("Custom plug needs PluggableObject");
                }
            }
            if(s.SocketTag!=null)m.hoseSocketTag=s.SocketTag;
        }

    }
}
