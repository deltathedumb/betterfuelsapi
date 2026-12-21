using UnityEngine;
using BetterFuelsApi;

namespace CustomFuelExample
{
    public static class PumpExample
    {
        public static void Register() => Api.RegisterModel("betterfuelsapi.pump",Pump);
        internal static GameObject Pump(StopContext c)
        {
            var model=new GameObject("Oil meter");
            model.transform.SetParent(c.Mount,false);
            var dark=new Color(.12f,.16f,.17f); var paint=new Color(.58f,.23f,.08f);
            var brass=new Color(.86f,.61f,.24f);
            GameObject Part(string name,PrimitiveType type,Vector3 pos,Vector3 size,Color color,float z=0)
            {
                var go=GameObject.CreatePrimitive(type);go.name=name;
                go.transform.SetParent(model.transform,false);
                go.transform.localPosition=pos;go.transform.localScale=size;go.transform.localRotation=Quaternion.Euler(0,0,z);
                go.GetComponent<Renderer>().material.color=color;return go;
            }
            Part("Foot",PrimitiveType.Cube,new Vector3(0,.06f,0),new Vector3(.74f,.12f,.64f),dark);
            Part("Column",PrimitiveType.Cylinder,new Vector3(0,.76f,0),new Vector3(.46f,.66f,.46f),paint);
            foreach(float y in new[]{.22f,1.31f})Part("Collar",PrimitiveType.Cylinder,new Vector3(0,y,0),new Vector3(.51f,.045f,.51f),dark);
            Part("Head",PrimitiveType.Cube,new Vector3(0,1.48f,0),new Vector3(.58f,.34f,.48f),paint);
            Part("Flow",PrimitiveType.Cube,new Vector3(0,1.48f,-.25f),new Vector3(.4f,.14f,.03f),brass);
            Part("Riser",PrimitiveType.Cylinder,new Vector3(0,1.92f,0),new Vector3(.11f,.3f,.11f),dark);
            Part("Arm",PrimitiveType.Cylinder,new Vector3(.51f,2.2f,0),new Vector3(.11f,.56f,.11f),dark,90);
            Part("Spout",PrimitiveType.Cylinder,new Vector3(1.03f,2.08f,0),new Vector3(.13f,.17f,.13f),brass);
            var end=new GameObject("Outlet").transform;end.SetParent(model.transform,false);
            end.localPosition=new Vector3(1.03f,1.9f,0);end.localRotation=Quaternion.Euler(90,0,0);
            return model;
        }
    }
}
