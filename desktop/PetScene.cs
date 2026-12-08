using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;

public enum FaceExpression : byte
{
    Motion = 0, Neutral = 1, Smile = 2, Sleepy = 5, Surprise = 6, Puzzled = 7, Angry = 8, Sunglasses = 9
}

public sealed class PetScene : IDisposable
{
    private sealed class Clip
    {
        public long Offset;
        public int Count;
    }

    private readonly Dictionary<string, Clip> clips = new Dictionary<string, Clip>();
    private readonly MatrixTransform3D[] bones;
    private readonly FileStream modelFile;
    private readonly int frameSize;
    private byte[] activeFrames;
    private string activeClip;
    private readonly Dictionary<int, List<Model3DGroup>> faces = new Dictionary<int, List<Model3DGroup>>();
    private readonly ScaleTransform3D hidden = new ScaleTransform3D(0, 0, 0);
    private readonly AxisAngleRotation3D heading = new AxisAngleRotation3D(new Vector3D(0, 0, 1), 0);
    private FaceExpression expression;
    private int speechMouth;
    internal int ControllerState { get; private set; }

    public Viewport3D View { get; private set; }
    internal FaceExpression VisibleExpression { get { return expression; } }
    public double Angle
    {
        get { return heading.Angle; }
        set { heading.Angle = ((value % 360) + 360) % 360; }
    }

    public PetScene(string path)
    {
        var model = new Model3DGroup { Transform = new RotateTransform3D(heading) };
        hidden.Freeze();
        modelFile = File.OpenRead(path);
        using (var data = new BinaryReader(modelFile, Encoding.UTF8, true))
        {
            if (Encoding.ASCII.GetString(data.ReadBytes(8)) != "XPAL3D02")
                throw new InvalidDataException("Invalid EX-PAL model format.");
            int boneCount = data.ReadInt32();
            frameSize = 1 + 48 * boneCount;
            int meshCount = data.ReadInt32();
            int clipCount = data.ReadInt32();
            bones = new MatrixTransform3D[boneCount];
            var parts = new Model3DGroup[boneCount];
            for (int i = 0; i < boneCount; i++)
            {
                bones[i] = new MatrixTransform3D();
                parts[i] = new Model3DGroup { Transform = bones[i] };
                model.Children.Add(parts[i]);
            }
            for (int i = 0; i < meshCount; i++)
            {
                int bone = data.ReadInt32();
                int expression = data.ReadByte();
                var color = Color.FromRgb(data.ReadByte(), data.ReadByte(), data.ReadByte());
                double metallic = data.ReadByte() / 255.0;
                double roughness = data.ReadByte() / 255.0;
                int vertexCount = data.ReadInt32();
                int indexCount = data.ReadInt32();
                var positions = new Point3DCollection(vertexCount);
                var normals = new Vector3DCollection(vertexCount);
                var indices = new Int32Collection(indexCount);
                for (int j = 0; j < vertexCount; j++)
                {
                    positions.Add(new Point3D(data.ReadSingle(), data.ReadSingle(), data.ReadSingle()));
                    normals.Add(new Vector3D(data.ReadSingle(), data.ReadSingle(), data.ReadSingle()));
                }
                for (int j = 0; j < indexCount; j++) indices.Add(data.ReadInt32());
                var mesh = new MeshGeometry3D { Positions = positions, Normals = normals, TriangleIndices = indices };
                var material = MakeMaterial(color, metallic, roughness, expression == 3 || expression == 41 || expression == 42);
                // Small flat face decals are visible from either side during a profile orbit.
                var piece = new GeometryModel3D(mesh, material);
                if (expression != 0) piece.BackMaterial = material;
                piece.Freeze();
                if (expression == 0 || expression == 3)
                {
                    parts[bone].Children.Add(piece);
                }
                else
                {
                    var expressionGroup = new Model3DGroup();
                    expressionGroup.Children.Add(piece);
                    parts[bone].Children.Add(expressionGroup);
                    List<Model3DGroup> variants;
                    if (!faces.TryGetValue(expression, out variants))
                        faces[expression] = variants = new List<Model3DGroup>();
                    variants.Add(expressionGroup);
                }
            }
            for (int i = 0; i < clipCount; i++)
            {
                string name = Encoding.ASCII.GetString(data.ReadBytes(data.ReadByte()));
                int count = data.ReadInt32();
                clips.Add(name, new Clip { Offset = modelFile.Position, Count = count });
                modelFile.Position += (long)frameSize * count;
            }
            if (modelFile.Position != modelFile.Length) throw new InvalidDataException("Truncated EX-PAL motion library.");
        }

        var lights = new Model3DGroup();
        lights.Children.Add(new AmbientLight(Color.FromRgb(100, 104, 110)));
        lights.Children.Add(new DirectionalLight(Color.FromRgb(208, 206, 201), new Vector3D(.48, .64, -1)));
        lights.Children.Add(new DirectionalLight(Color.FromRgb(92, 105, 125), new Vector3D(-.75, .22, -.36)));
        lights.Children.Add(new DirectionalLight(Color.FromRgb(119, 114, 106), new Vector3D(.25, -1, -.72)));
        lights.Children.Add(new DirectionalLight(Color.FromRgb(84, 111, 144), new Vector3D(.88, -.30, -.22)));
        View = new Viewport3D();
        View.ClipToBounds = true;
        View.Camera = new OrthographicCamera(new Point3D(-3.45,-9.8,3.57),
            new Vector3D(3.45,9.6,-2.14), new Vector3D(0,0,1), 4.45);
        View.Children.Add(new ModelVisual3D { Content = lights });
        View.Children.Add(new ModelVisual3D { Content = model });
    }

    public int FrameCount(string clip) { return clips[clip].Count; }

    private static Material MakeMaterial(Color color, double metallic, double roughness, bool screen)
    {
        if (metallic < .15 && !screen) return new DiffuseMaterial(new SolidColorBrush(color));
        var coating = new MaterialGroup();
        Color diffuse = ScaledColor(color, 1 - metallic * .15);
        coating.Children.Add(new DiffuseMaterial(new SolidColorBrush(diffuse)));
        if (screen)
        {
            coating.Children.Add(new EmissiveMaterial(new SolidColorBrush(ScaledColor(color, .085))));
        }
        else
        {
            Color sheen = Color.FromRgb((byte)(140 + color.R * .37), (byte)(146 + color.G * .37),
                                        (byte)(157 + color.B * .37));
            double spread = Math.Max(.15, roughness);
            if (metallic >= .75)
                coating.Children.Add(new SpecularMaterial(new SolidColorBrush(ScaledColor(sheen, .32)), 18));
            coating.Children.Add(new SpecularMaterial(new SolidColorBrush(ScaledColor(sheen, .48 + metallic * .52)),
                11 + 4 / (spread * spread)));
        }
        return coating;
    }

    private static Color ScaledColor(Color color, double scale)
    {
        return Color.FromRgb((byte)(color.R * scale), (byte)(color.G * scale), (byte)(color.B * scale));
    }

    public void SetFrame(string clip, int index, FaceExpression preference = FaceExpression.Motion)
    {
        if (activeClip != clip)
        {
            Clip descriptor = clips[clip];
            int count = descriptor.Count * frameSize;
            if (activeFrames == null || activeFrames.Length < count) activeFrames = new byte[count];
            modelFile.Position = descriptor.Offset;
            for (int offset = 0; offset < count;)
            {
                int read = modelFile.Read(activeFrames, offset, count - offset);
                if (read == 0) throw new EndOfStreamException();
                offset += read;
            }
            activeClip = clip;
        }
        int p = index * frameSize;
        byte flags = activeFrames[p++];
        bool smile = (flags & 1) != 0;
        for (int i = 0; i < bones.Length; i++, p += 48)
        {
            bones[i].Matrix = new Matrix3D(
                Read(p),Read(p+4),Read(p+8),0, Read(p+12),Read(p+16),Read(p+20),0,
                Read(p+24),Read(p+28),Read(p+32),0, Read(p+36),Read(p+40),Read(p+44),1);
        }
        var requested = preference == FaceExpression.Motion ? (smile ? FaceExpression.Smile : FaceExpression.Neutral) : preference;
        int controllerState = flags >> 1;
        if (requested == expression && controllerState == ControllerState) return;
        expression = requested;
        ControllerState = controllerState;
        UpdateFace();
    }

    internal void SetSpeechMouth(int mouth)
    {
        if (mouth == speechMouth) return;
        speechMouth = mouth;
        UpdateFace();
    }

    private void UpdateFace()
    {
        foreach (var variant in faces)
        {
            if (variant.Key >= 40)
            {
                bool showProp = variant.Key == 43 ? ControllerState >= 4 : ControllerState > 0 && ControllerState < 4 &&
                    (variant.Key == 40 || variant.Key == 39 + ControllerState);
                foreach (var group in variant.Value) group.Transform = showProp ? Transform3D.Identity : hidden;
                continue;
            }
            bool show = variant.Key == (int)expression;
            int mouth = speechMouth != 0 ? speechMouth : ControllerState == 5 ? 1 : 0;
            if (mouth != 0)
                show |= variant.Key == 9 + mouth;
            else
                show |= variant.Key == 20 + (int)expression ||
                    (variant.Key == 4 && (expression == FaceExpression.Neutral || expression == FaceExpression.Smile));
            foreach (var group in variant.Value) group.Transform = show ? Transform3D.Identity : hidden;
        }
    }

    private float Read(int offset) { return BitConverter.ToSingle(activeFrames, offset); }
    public void Dispose() { modelFile.Dispose(); }
}
