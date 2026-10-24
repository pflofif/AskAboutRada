using System.Xml.Linq;
using Rada.Core.ParlaMint;
using Rada.Pipeline.Ingest.ParlaMint;

namespace Rada.Pipeline.Tests.Ingest;

public class RegistryReaderTests
{
    [Fact]
    public void Reads_persons_with_birth_photos_and_affiliations()
    {
        var persons = RegistryReader.ReadPersons(Tei.Load(Fixtures.Path("parlamint/ParlaMint-UA-listPerson.xml")));

        var razumkov = persons.Single(p => p.PersonId == "ДмитроОлександровичРазумков.1983");
        Assert.Equal("Разумков Дмитро Олександрович", razumkov.CurrentName.FullName);
        Assert.Equal("разумков|до", razumkov.CurrentName.ShortKey);
        Assert.Equal(1983, razumkov.BirthYear);
        Assert.Contains(razumkov.PhotoUrls, url => url.Contains("dep_img9", StringComparison.Ordinal));
        Assert.Contains(razumkov.Affiliations, a => a is { OrgId: "ВРУ", Role: "member", Term: "ВРУ.9" });
    }

    [Fact]
    public void Name_changes_are_kept_as_dated_variants()
    {
        var persons = RegistryReader.ReadPersons(XDocument.Parse("""
            <listPerson xmlns="http://www.tei-c.org/ns/1.0">
              <person xml:id="ІринаВалеріївнаАллахвердієва.1978">
                <persName to="2023-05-16"><forename>Ірина</forename><surname type="patronym">Валеріївна</surname><surname>Аллахвердієва</surname></persName>
                <persName to="2023-05-16" xml:lang="uk-Latn"><forename>Iryna</forename><surname>Allachverdijeva</surname></persName>
                <persName from="2023-05-17"><forename>Ірина</forename><surname type="patronym">Валеріївна</surname><surname>Кормишкіна</surname></persName>
                <birth when="1978"/>
              </person>
            </listPerson>
            """));

        var person = Assert.Single(persons);
        Assert.Equal(2, person.Names.Count);
        Assert.Equal("аллахвердієва|ів", person.NameOn(new DateOnly(2021, 7, 1)).ShortKey);
        Assert.Equal("кормишкіна|ів", person.NameOn(new DateOnly(2023, 6, 1)).ShortKey);
        Assert.Null(person.BirthDate);
        Assert.Equal(1978, person.BirthYear);
    }

    [Fact]
    public void Reads_organisations_with_names_and_existence()
    {
        var orgs = RegistryReader.ReadOrgs(Tei.Load(Fixtures.Path("parlamint/ParlaMint-UA-listOrg.xml")));

        var servant = orgs.Single(o => o.OrgId == "fr.sn");
        Assert.Equal("parliamentaryGroup", servant.Kind);
        Assert.Equal("Фракція політичної партії \"Слуга народу\"", servant.Name);
        Assert.Equal("фСН", servant.Acronym);
        Assert.Equal(new DateOnly(2019, 8, 29), servant.From);
        Assert.Null(servant.To);
    }

    [Fact]
    public void Renaming_is_dated_with_when_and_alliances_with_from_and_to()
    {
        var relations = RegistryReader.ReadRelations(XDocument.Parse("""
            <listRelation xmlns="http://www.tei-c.org/ns/1.0">
              <relation name="renaming" when="2002-06-20" active="#fr.au" passive="#gr.au"/>
              <relation name="coalition" mutual="#fr.sn #fr.es" from="2019-08-29" to="2022" ana="#ВРУ.9"/>
            </listRelation>
            """));

        Assert.Equal(new OrgRelation("renaming", [], "fr.au", "gr.au", new DateOnly(2002, 6, 20), new DateOnly(2002, 6, 20), null) with { Mutual = relations[0].Mutual }, relations[0]);
        Assert.Equal(["fr.sn", "fr.es"], relations[1].Mutual);
        Assert.Equal(new DateOnly(2022, 12, 31), relations[1].To);
        Assert.Equal("ВРУ.9", relations[1].Term);
    }
}
