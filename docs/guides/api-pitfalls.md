# API pitfalls

> The mistakes that most often break Inventor scripts in C#: units, indices, VARIANT arguments, indexed properties, arrays, proxies.

## Units

- Lengths are always cm and angles radians, whatever the document units. Use `Mm(x)` and `Deg(x)`.
- The tools (`inspect`, `topology`, `expect`) report and take mm. Only the API itself uses cm.
- `object` arguments (VARIANT) such as distances and offsets take a number in API units, or an expression string with its unit (`"25 mm"`, `"90 deg"`), or a parameter name.

## Collections

- Collections are 1-based: `Faces[1]` is the first face, and `Faces[0]` is an error.
- `foreach (Face face in body.Faces)` works. COM collections are not generic, so start LINQ with `.Cast<T>()`: `body.Faces.Cast<Face>().Where(face => face.SurfaceType == SurfaceTypeEnum.kPlaneSurface)`.
- Build a collection to pass to the API with `Objects.CreateObjectCollection()`, then `.Add(item)`.

## Types and casts

- `App.ActiveDocument` is a `Document`. Cast it to `PartDocument`, `AssemblyDocument` or `DrawingDocument` to reach `ComponentDefinition`.
- The interop hides COM inheritance: an `ExtrudeFeature` is also a `PartFeature`, a `PartDocument` is also a `Document`. `api_lookup` shows "Inherits from".
- Enum values start with `k`: `DocumentTypeEnum.kPartDocumentObject`, `PartFeatureOperationEnum.kJoinOperation`.
- C# does not convert between these interfaces by itself: pass a `PartDocument` or an `AssemblyDocument` where a `Document` is expected with a cast, `(Document)assembly`.
- `occurrence.Definition.Document` fails with `E_FAIL` on an occurrence that has no document: a virtual component (`Definition is VirtualComponentDefinition`) or a suppressed one (`occurrence.Suppressed`). Test those first when a loop reads every occurrence's document or iProperties.
- `Parameter.Value` is a `double` only for numeric parameters: a text parameter gives a `string` and a true/false one a `bool`. Test `parameter.Value is double` before converting.
- A feature's profile cannot be swapped: setting `CutDefinition.Profile` (and the like) fails with `E_NOTIMPL`. Delete the feature and create it again with the new profile.
- `Face` has no `RangeBox`: use `face.Evaluator.RangeBox`. A corner round's radius comes from `definition.EdgeSetItem[i].Radius` as an `object`; it is a `Parameter`.
- A constraint placed on one hole of a pattern points to that hole by its index. When the pattern gets fewer instances, the constraint moves to another hole or loses its reference: after changing a pattern's count, check the constraints on it and place them again on the hole found by position.
- A weldment's welds are `WeldmentComponentDefinition.Welds`, which holds `WeldBeads` and `CosmeticWelds` and is indexed by `Item`; it has no `FilletWelds`.
- `AllLeafOccurrences`, `AllReferencedOccurrences[document]`, `OccurrencePath` and `SubOccurrences` return a `ComponentOccurrencesEnumerator`, not `ComponentOccurrences`: a method that takes one does not take the other. Iterate with `foreach (ComponentOccurrence occurrence in ...)`.
- Members that look obvious and do not exist: `File.ReadOnly` (read `System.IO.FileInfo(document.FullFileName).IsReadOnly`), `DrawingCurve.Radius` (a circle's size comes from its `ModelGeometry`, or from `StartPoint` and `CenterPoint`). Look a member up with `api_lookup` before using it.

## Indexed properties and methods with array arguments

- Some properties take an argument. C# calls them with brackets, such as `attributeSets.NameIsUsed["Set"]` or `occurrences.ItemByName["Tube:1"]`.
- A few properties have a getter and a setter of different types and cannot be used as properties. Call `get_X()` and `set_X(value)`: for example `parameter.get_Units()`.
- Methods that fill arrays take them with `ref` and need arrays created first. For example:

```csharp
var body = ((PartDocument)ActiveDocument!).ComponentDefinition.SurfaceBodies[1];
Face face = body.Faces[1];
double[] points = { face.PointOnFace.X, face.PointOnFace.Y, face.PointOnFace.Z };
double[] normals = new double[3];
face.Evaluator.GetNormalAtPoint(ref points, ref normals);
return $"{normals[0]}, {normals[1]}, {normals[2]}";
```

- `out` parameters are real outputs: `occurrence.GetDegreesOfFreedom(out int translations, out _, out int rotations, out _, out _)`.

`SurfaceBody.IsPointInside` takes the point as an array of three coordinates, by reference, not a `Point`; in C# call its getter:

```csharp
var body = ((PartDocument)ActiveDocument).ComponentDefinition.SurfaceBodies[1];
double[] point = [Mm(10), Mm(5), Mm(2)];
ContainmentEnum where = body.get_IsPointInside(ref point, false);
return where.ToString();
```

To take one loop out of a feature with several (a notch out of a cut or a sheet metal face), the feature's own profile does not change: `ProfilePath.Delete()` on it fails with `E_INVALIDARG`. Deleting the loop's lines in the sketch is enough for a cut, which recomputes with the loops left, but a face feature keeps the old loops and fails. What worked on a real part: move the end of part to just after the sketch, delete the feature keeping its sketch, build a new profile, delete the unwanted paths from it (on a new profile `Delete` works), create the feature again, then the features that depended on it (a corner round, for example), and move the end of part back.

```csharp
var definition = (SheetMetalComponentDefinition)((PartDocument)ActiveDocument).ComponentDefinition;
var features = (SheetMetalFeatures)definition.Features;
var sketch = (PlanarSketch)definition.Sketches["Sketch5"];
((FaceFeature)definition.Features["Face2"]).Delete(true, true, true);
sketch.SetEndOfPart(false);

Profile profile = sketch.Profiles.AddForSolid();
foreach (ProfilePath path in profile.Cast<ProfilePath>().ToList())
{
    // Keep the loops that are not the notch: here, the ones away from the middle.
    var points = path.Cast<ProfileEntity>().Select(entity => entity.StartSketchPoint.Geometry).ToList();
    if (points.All(point => Math.Abs(point.X) < Mm(25)))
    {
        path.Delete();
    }
}

FaceFeature face = features.FaceFeatures.Add(features.FaceFeatures.CreateFaceFeatureDefinition(profile));
definition.SetEndOfPartToTopOrBottom(false);
return $"{face.Name}: {face.HealthStatus}, {profile.Count} loops";
```

## Assemblies: proxies

- A face, edge or work plane of a part is not valid in an assembly. Use its proxy: `occurrence.CreateGeometryProxy(entity, out object proxy)`, or `Named(occurrence, "name")` for named entities.
- `occurrence.SurfaceBodies` already returns proxies, in assembly coordinates.
- A proxy's `NativeObject` is the entity in the part.

## Errors

- `COMException` with `E_INVALIDARG` (0x80070057) usually means a wrong argument: a part entity used instead of a proxy, a wrong enum value, or a value in mm instead of cm.
- `E_FAIL` (0x80004005) often means the geometry could not be built: a profile that is not closed, or an extent that does not reach anything. Check the sketch and the numbers.
- A failed feature can leave a sketch behind. The transaction rolls it back only in the document that was active when the script started.
- `E_INVALIDARG` comes through as `ArgumentException`, not `COMException`. A name that is not there, such as `Occurrences.ItemByName["Missing:1"]` or `Documents.ItemByName[path]` for a document that is not loaded, throws it.
- `DrawingViews.AddBaseView` fails with `E_FAIL` when the model has never been saved: save the part or assembly first.
- A feature whose health is `kBeyondStopNodeHealth` is below the End of Part marker: it is not broken, just not computed.

## Inventor in another language

- Names Inventor generates follow its language: "Extrusão1", "Inserir:1", a BOM view called "Estruturada". Find objects by type, not by name: `BOMViews` by `ViewType == BOMViewTypeEnum.kStructuredBOMViewType`, features by `Type` or with `is ExtrudeFeature`.
- Units come back in that language too, such as "grau" for degrees in `Parameter.Expression`. Expressions you write may use English unit names ("10 deg", "10.5 mm"): Inventor accepts them in every language, with a dot or a comma.
- `Parameter.Units` has a getter and a setter of different types, which C# cannot use as a property: call `parameter.get_Units()`.

## Files

- Inventor keeps the path you pass. `SaveAs("C:/Work/Tube.ipt")` stores forward slashes, and `Documents.ItemByName` then needs the same spelling. Build paths with `System.IO.Path.Combine` and backslashes.
- Drawing DWG and DXF: `SaveAs(path, true)` opens Inventor's export options dialog even with `SilentOperation` on. The translator add-ins take the options in the call, and the DWG one needs a configuration file (`Export_Acad_IniFile`). The ones Inventor installs in `Design Data\DWG-DXF` pack the output into a zip (`USE TRANSMITTAL=Yes`). The `export` tool handles all this.
