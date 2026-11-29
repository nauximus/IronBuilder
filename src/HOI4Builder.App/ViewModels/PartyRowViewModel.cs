using System.Collections.Generic;
using System.Globalization;
using HOI4Builder.Core.Projects;

namespace HOI4Builder.App.ViewModels;

public sealed class PartyRowViewModel : ViewModelBase
{
    private readonly CountryPartiesViewModel _owner;
    private readonly Country _country;

    public PartyRowViewModel(CountryPartiesViewModel owner, Country country, string id, bool isMissing)
    {
        _owner = owner;
        _country = country;
        Id = id;
        IsMissing = isMissing;
    }

    public string Id { get; }

    public bool IsMissing { get; }

    public string Display => IsMissing ? $"{Id} (missing)" : Id;

    public void Refresh() => OnPropertyChanged(string.Empty);

    public string Popularity
    {
        get => _country.PartyPopularity.GetValueOrDefault(Id).ToString(CultureInfo.InvariantCulture);
        set
        {
            value = value?.Trim() ?? "";
            if (value.Length == 0)
                value = "0";
            
            if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var percent) || percent > 100)
            {
                _owner.Fail("Popularity must be a whole number from 0 to 100.");
                OnPropertyChanged(); // puts the old value back
                return;
            }

            _owner.Edit($"Set {Id} popularity of {_country.Tag}",
                () => _country.PartyPopularity.GetValueOrDefault(Id),
                SetPopularity,
                percent);
            
            OnPropertyChanged();    // re-shows 0 if the box was left empty
        }
    }

    public string ShortName
    {
        get => GetPartyText(longName: false);
        set => _owner.Edit($"Set {Id} party name of {_country.Tag}",
            () => GetPartyText(longName: true), x => SetPartyText(longName: true, x), value?.Trim() ?? "");
    }
    public string LongName
    {
        get => GetPartyText(longName: true);
        set => _owner.Edit($"Set {Id} party long name of {_country.Tag}",
            () => GetPartyText(longName: true), x => SetPartyText(longName: true, x), value?.Trim() ?? "");
    }

    public string IdeologyName
    {
        get => _country.IdeologyNames.GetValueOrDefault(Id, "");
        set => _owner.Edit($"Set {Id} ideology name of {_country.Tag}",
            () => GetPartyText(longName: true), x => SetPartyText(longName: true, x), value?.Trim() ?? "");
    }

    // dictionary : absent and empty mean the same thing, so empty removes the entry
    private void SetPopularity(int percent)
    {
        if (percent == 0)
            _country.PartyPopularity.Remove(Id);
        else
            _country.PartyPopularity[Id] = percent;
    
    }

    private string GetPartyText(bool longName)
        => _country.PartyNames.TryGetValue(Id, out var party) ? (longName ? party.LongName : party.Name) : "";
    
    private void SetPartyText(bool longName, string text)
    {
        if (!_country.PartyNames.TryGetValue(Id, out var party))
        {
            if (text.Length == 0)
                return;
            
            party = new PartyName();
            _country.PartyNames[Id] = party;
        }

        if (longName)
            party.LongName = text;
        else
            party.Name = text;
        
        if (party.Name.Length == 0 && party.LongName.Length == 0)
            _country.PartyNames.Remove(Id);
    }

    private void SetIdeologyName(string text)
    {
        if (text.Length == 0)
            _country.IdeologyNames.Remove(Id);
        else
            _country.IdeologyNames[Id] = text;
    }

}