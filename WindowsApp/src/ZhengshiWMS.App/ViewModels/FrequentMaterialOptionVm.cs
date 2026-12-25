using CommunityToolkit.Mvvm.ComponentModel;
using ZhengshiWMS.Core.Contracts;

namespace ZhengshiWMS.App.ViewModels;

public sealed partial class FrequentMaterialOptionVm : ObservableObject
{
    public OutboundCustomerMaterialItem Item { get; }
    public MaterialItem MaterialSnapshot { get; }

    [ObservableProperty] private bool _isPicked;

    public string MaterialId => Item.MaterialId;
    public string Name => Item.Name;
    public string Model => Item.Model;
    public string Specification => Item.Specification;
    public string Unit => Item.Unit;
    public string Material => Item.Material;
    public long DeliveryCount => Item.DeliveryCount;
    public bool IsCustomerFrequent => DeliveryCount > 0;

    public string PrimaryTitle => !string.IsNullOrWhiteSpace(Model)
        ? Model
        : (!string.IsNullOrWhiteSpace(Name) ? Name : "(未命名货物)");

    public string SubLine
    {
        get
        {
            var parts = new List<string>(5);
            if (!string.IsNullOrWhiteSpace(Model) && !string.IsNullOrWhiteSpace(Name))
            {
                parts.Add(Name);
            }
            if (!string.IsNullOrWhiteSpace(Specification))
            {
                parts.Add(Specification);
            }
            if (!string.IsNullOrWhiteSpace(Material))
            {
                parts.Add(Material);
            }
            if (!string.IsNullOrWhiteSpace(Unit))
            {
                parts.Add($"单位:{Unit}");
            }
            if (DeliveryCount > 0)
            {
                parts.Add($"历史 {DeliveryCount} 次");
            }
            return string.Join(" · ", parts);
        }
    }

    public string ActionText => IsPicked ? "✓ 已选" : "+ 选上";

    partial void OnIsPickedChanged(bool value) => OnPropertyChanged(nameof(ActionText));

    public FrequentMaterialOptionVm(OutboundCustomerMaterialItem item, bool isPicked)
    {
        Item = item;
        MaterialSnapshot = new MaterialItem
        {
            Id = item.MaterialId,
            Name = item.Name,
            Model = item.Model,
            Specification = item.Specification,
            Unit = item.Unit,
            Material = item.Material,
            SurfaceTreatment = item.SurfaceTreatment,
            StrengthGrade = item.StrengthGrade
        };
        _isPicked = isPicked;
    }

    public FrequentMaterialOptionVm(MaterialItem material, bool isPicked, long deliveryCount = 0)
    {
        MaterialSnapshot = material;
        Item = new OutboundCustomerMaterialItem
        {
            MaterialId = material.Id,
            Name = material.Name,
            Model = material.Model,
            Specification = material.Specification,
            Unit = material.Unit,
            Material = material.Material,
            SurfaceTreatment = material.SurfaceTreatment,
            StrengthGrade = material.StrengthGrade,
            DeliveryCount = deliveryCount
        };
        _isPicked = isPicked;
    }
}
