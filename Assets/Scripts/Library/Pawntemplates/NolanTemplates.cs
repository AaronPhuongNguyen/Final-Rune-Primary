using UnityEngine;

[CreateAssetMenu(menuName = "Template/Nolan")]
public class NolanTemplate : PawnTemplate   // in NolanTemplate.cs
{
    public float SwipeRadius = 1.8f;
}
// in Nolan: TemplateAs<NolanTemplate>()?.SwipeRadius