using System.Linq;
using Architecte.Core.Config;
using Architecte.Core.Generation;
using Architecte.Core.Layout;
using Architecte.Core.Stats;

namespace Architecte.Core.Tests.Services
{
    public class ServiceProfileTests
    {
        private static BuildingConfig Service(ServiceType t, int w = 4, int d = 4, ulong seed = 11)
        {
            var c = new BuildingConfig { Id = "svc_" + t.Id, Name = "Svc", Width = w, Depth = d, Seed = seed, Zone = ZoneKind.Residential, Density = Density.High };
            BuildingProfile.SetServiceType(c, t);
            return c;
        }

        // ------------------------------------------------------------------ serialization

        [Fact]
        public void GrowableJson_HasNoServiceMembers()
        {
            var json = BuildingConfigSerializer.ToJson(new BuildingConfig { Id = "g", Name = "G" });
            Assert.DoesNotContain("\"kind\"", json);
            Assert.DoesNotContain("\"service\"", json);
            Assert.DoesNotContain("\"template\"", json);
        }

        [Fact]
        public void OldJson_LoadsAsGrowable_AndRewritesIdentically()
        {
            const string old = "{\"formatVersion\":1,\"generatorVersion\":2,\"id\":\"old_one\",\"name\":\"Old\",\"width\":3,\"depth\":2,\"zone\":\"Commercial\",\"density\":\"Low\",\"styleId\":\"vanilla\",\"seed\":\"42\",\"layoutMode\":\"Auto\",\"geometryLevels\":[1,3,5],\"styleOptions\":{}}";
            var c = BuildingConfigSerializer.FromJson(old);
            Assert.Equal(BuildingKind.Growable, c.Kind);
            Assert.Equal(ServiceKind.None, c.Service);
            Assert.False(c.IsService);
            Assert.Null(BuildingProfile.ServiceTypeOf(c));
            Assert.Equal(old, BuildingConfigSerializer.ToJson(c, pretty: false));
            Assert.Empty(BuildingConfigSerializer.Validate(c));
        }

        [Theory]
        [InlineData("police")]
        [InlineData("fire")]
        [InlineData("clinic")]
        [InlineData("power-solar")]
        [InlineData("power-gas")]
        public void ServiceConfig_RoundTripsThroughJsonAndShareCode(string id)
        {
            var t = ServiceTypes.ById(id)!;
            var c = Service(t);
            c.Template = id == "police" ? "PoliceStation01" : "";
            var back = BuildingConfigSerializer.FromJson(BuildingConfigSerializer.ToJson(c));
            Assert.Equal(BuildingKind.Service, back.Kind);
            Assert.Equal(t.Kind, back.Service);
            Assert.Equal(t.Variant, back.ServiceVariant);
            Assert.Equal(c.Template, back.Template);
            Assert.Same(t, BuildingProfile.ServiceTypeOf(back));
            Assert.Empty(BuildingConfigSerializer.Validate(back));

            var code = ShareCode.Encode(c);
            Assert.True(ShareCode.TryDecode(code, out var shared, out var err), err);
            Assert.Equal(t.Kind, shared!.Service);
            Assert.Equal(t.Variant, shared.ServiceVariant);
        }

        [Fact]
        public void Clone_CopiesServiceFields()
        {
            var c = Service(ServiceTypes.Solar);
            c.Template = "X";
            var k = c.Clone();
            Assert.Equal(c.Kind, k.Kind);
            Assert.Equal(c.Service, k.Service);
            Assert.Equal(c.ServiceVariant, k.ServiceVariant);
            Assert.Equal("X", k.Template);
            Assert.NotSame(c.StyleOptions, k.StyleOptions);
        }

        [Fact]
        public void Validate_RejectsUnknownServiceTypes()
        {
            var c = Service(ServiceTypes.Police);
            c.Service = ServiceKind.None;
            Assert.Contains(BuildingConfigSerializer.Validate(c), e => e.Contains("service type"));
            c.Service = ServiceKind.Power;
            c.ServiceVariant = "nuclear";
            Assert.Contains(BuildingConfigSerializer.Validate(c), e => e.Contains("service type"));
            c.ServiceVariant = "SOLAR"; // case-insensitive
            Assert.Empty(BuildingConfigSerializer.Validate(c));
        }

        [Fact]
        public void UnknownServiceName_IsAFormatError()
        {
            var json = BuildingConfigSerializer.ToJson(Service(ServiceTypes.Fire)).Replace("\"Fire\"", "\"Dragons\"");
            Assert.False(BuildingConfigSerializer.TryFromJson(json, out _, out var error));
            Assert.Contains("service", error);
        }

        [Fact]
        public void LotLimits_ServicesKeepTheGrowableMaximum()
        {
            var c = Service(ServiceTypes.Police, 8, 6);
            Assert.Empty(BuildingConfigSerializer.Validate(c));
            c.Width = 9;
            Assert.Contains(BuildingConfigSerializer.Validate(c), e => e.StartsWith("Width"));
            c.Width = 8; c.Depth = 7;
            Assert.Contains(BuildingConfigSerializer.Validate(c), e => e.StartsWith("Depth"));
        }

        // ------------------------------------------------------------------ profile

        [Fact]
        public void SetServiceType_UsesAppearanceAndOneLevel_AndBack()
        {
            var c = Service(ServiceTypes.Police);
            Assert.Equal(ZoneKind.Office, c.Zone);
            Assert.Equal(Density.Low, c.Density);
            Assert.Equal(new[] { 1 }, c.GeometryLevels);
            Assert.Equal(ParkingMode.Surface, ParkingModes.Resolve(c));
            BuildingProfile.SetServiceType(c, null);
            Assert.Equal(BuildingKind.Growable, c.Kind);
            Assert.Equal(ServiceKind.None, c.Service);
            Assert.Equal("", c.ServiceVariant);
        }

        [Fact]
        public void TemplateName_DefaultsToTheTypesTemplate()
        {
            var c = Service(ServiceTypes.Clinic);
            Assert.Equal("MedicalClinic02", BuildingProfile.TemplateName(c));
            c.Template = "MedicalClinic01";
            Assert.Equal("MedicalClinic01", BuildingProfile.TemplateName(c));
            Assert.Equal("", BuildingProfile.TemplateName(new BuildingConfig()));
        }

        [Fact]
        public void PoliceDesign_GeneratesOneLevelWithAMesh_IgnoringTheStoredZone()
        {
            var c = Service(ServiceTypes.Police);
            c.Zone = ZoneKind.Residential; c.Density = Density.High; c.GeometryLevels = new[] { 1, 3, 5 }; // stale values
            var g = new BuildingGenerator().Generate(c);
            Assert.Single(g.Geometries);
            Assert.Same(ServiceTypes.Police, g.Service);
            Assert.Equal(ZoneKind.Office, g.Config.Zone);
            Assert.Equal(Density.Low, g.Config.Density);
            for (var l = 1; l <= 5; l++) Assert.Same(g.ForLevel(1), g.ForLevel(l));
            Assert.True(g.ForLevel(1).Lod0!.TriangleCount > 0);
            Assert.True(g.FloorArea > 0);
            Assert.Equal(0, g.SolarRows);
        }

        [Fact]
        public void SolarDesign_FillsAPanelField()
        {
            var g = new BuildingGenerator().Generate(Service(ServiceTypes.Solar, 5, 4));
            Assert.Equal(0, g.Layout.Count(CellFunction.Empty));
            Assert.Equal(1, g.Layout.Count(CellFunction.Building));
            var gardens = g.Layout.Count(CellFunction.Garden);
            Assert.Equal(5 * 3, gardens); // every cell behind the front row
            Assert.Equal(gardens * 2, g.SolarRows);
            g.ForLevel(1).Lod0!.Validate();
        }

        [Fact]
        public void SolarCells_KeepPaintedCells()
        {
            var c = Service(ServiceTypes.Solar, 3, 2);
            c.Cells = new[] { CellFunction.Road, CellFunction.Empty, CellFunction.Empty, CellFunction.Building, CellFunction.Empty, CellFunction.Parking };
            c.LayoutMode = LayoutMode.Manual;
            var cells = BuildingProfile.SolarCells(c);
            Assert.Equal(new[] { CellFunction.Road, CellFunction.Walkway, CellFunction.Walkway, CellFunction.Building, CellFunction.Garden, CellFunction.Parking }, cells);
        }

        [Fact]
        public void Generation_IsDeterministic()
        {
            var a = new BuildingGenerator().Generate(Service(ServiceTypes.Fire, 5, 4, 99));
            var b = new BuildingGenerator().Generate(Service(ServiceTypes.Fire, 5, 4, 99));
            Assert.Equal(a.ForLevel(1).Lod0!.TriangleCount, b.ForLevel(1).Lod0!.TriangleCount);
            Assert.Equal(a.FloorArea, b.FloorArea);
            Assert.Equal(a.Layout.ToArray(), b.Layout.ToArray());
        }

        // ------------------------------------------------------------------ scaling

        [Theory]
        [InlineData(6, 0.5f, 3)]
        [InlineData(1, 0.5f, 1)]   // never scaled down to zero
        [InlineData(5, 0.5f, 3)]   // 2.5 rounds away from zero
        [InlineData(0, 2f, 0)]
        [InlineData(-3, 2f, -3)]
        [InlineData(10, 1.37f, 14)]
        public void Scale_RoundsAndKeepsAtLeastOne(int v, float r, int expected) => Assert.Equal(expected, ServiceScaling.Scale(v, r));

        [Fact]
        public void Ratio_IsClampedToHalfAndDouble()
        {
            // Solar: an 8x6 lot against a 36x69 plant is far below 0.5.
            Assert.Equal(0.5f, ServiceScaling.Ratio(ServiceTypes.Solar, 8, 6, 100f, 36, 69));
            Assert.True(ServiceScaling.RawRatio(ServiceTypes.Solar, 8, 6, 100f, 36, 69) < 0.05f);
            // Civic: the template's estimated floor area gives exactly 1.
            var templateFloor = 25 * ServiceScaling.CellArea * ServiceScaling.TemplateFloorAreaPerLotArea;
            Assert.Equal(1f, ServiceScaling.Ratio(ServiceTypes.Police, 4, 4, templateFloor, 5, 5), 3);
            Assert.Equal(2f, ServiceScaling.Ratio(ServiceTypes.Police, 8, 6, templateFloor * 5, 5, 5));
            Assert.Equal(0.5f, ServiceScaling.Ratio(ServiceTypes.Fire, 1, 1, 10f, 5, 5));
            // Lot basis ignores the floor area.
            Assert.Equal(ServiceScaling.Ratio(ServiceTypes.Gas, 8, 6, 1f, 8, 6), ServiceScaling.Ratio(ServiceTypes.Gas, 8, 6, 1e6f, 8, 6));
        }

        [Fact]
        public void Ratio_OfAGeneratedPoliceStation_IsInRange()
        {
            var g = new BuildingGenerator().Generate(Service(ServiceTypes.Police, 4, 4));
            var r = ServiceScaling.Ratio(ServiceTypes.Police, 4, 4, g.FloorArea, ServiceTypes.Police.TemplateLotWidth, ServiceTypes.Police.TemplateLotDepth);
            Assert.InRange(r, ServiceScaling.MinRatio, ServiceScaling.MaxRatio);
        }

        [Fact]
        public void Catalog_IdsAreUniqueAndFindable()
        {
            Assert.Equal(ServiceTypes.All.Count, ServiceTypes.All.Select(t => t.Id).Distinct().Count());
            foreach (var t in ServiceTypes.All)
            {
                Assert.Same(t, ServiceTypes.ById(t.Id));
                Assert.Same(t, ServiceTypes.Find(t.Kind, t.Variant));
                Assert.False(string.IsNullOrEmpty(t.DefaultTemplate));
                Assert.False(string.IsNullOrEmpty(t.ToolbarCategory));
            }
            Assert.Same(ServiceTypes.Solar, ServiceTypes.Find(ServiceKind.Power, ""));
        }
    }
}
