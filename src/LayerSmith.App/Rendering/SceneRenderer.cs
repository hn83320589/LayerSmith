using System.Runtime.InteropServices;
using LayerSmith.Core.Geometry;
using LayerSmith.Core.Placement;
using LayerSmith.Presenters;
using OpenTK.Graphics.OpenGL4;

namespace LayerSmith.App.Rendering;

/// <summary>OpenGL 3.3 繪製底板、模型與問題標示。所有方法都必須在目前的 GL context 中呼叫。</summary>
internal sealed class SceneRenderer : IDisposable
{
    private const string MeshVertex = """
        #version 330 core
        layout(location = 0) in vec3 position;
        uniform mat4 transform;
        out vec3 world;
        void main() { world = position; gl_Position = transform * vec4(position, 1.0); }
        """;

    // 法向量由螢幕空間微分取得：每個面平整著色，且不必另外上傳法向量。
    private const string MeshFragment = """
        #version 330 core
        in vec3 world;
        uniform vec3 color;
        uniform vec3 eye;
        out vec4 result;
        void main() {
            vec3 n = normalize(cross(dFdx(world), dFdy(world)));
            vec3 view = normalize(eye - world);
            if (dot(n, view) < 0.0) n = -n;
            float light = 0.38 + 0.42 * max(dot(n, normalize(vec3(-0.4, -0.7, 0.9))), 0.0) + 0.25 * dot(n, view);
            result = vec4(color * light, 1.0);
        }
        """;

    // 核心模式不保證支援粗線，因此以數個像素的位移重複繪製。
    private const string LineVertex = """
        #version 330 core
        layout(location = 0) in vec3 position;
        uniform mat4 transform;
        uniform vec2 shift;
        void main() { gl_Position = transform * vec4(position, 1.0); gl_Position.xy += shift * gl_Position.w; gl_PointSize = 7.0; }
        """;

    private const string LineFragment = """
        #version 330 core
        uniform vec4 color;
        out vec4 result;
        void main() { result = color; }
        """;

    private readonly int _meshProgram = CreateProgram(MeshVertex, MeshFragment);
    private readonly int _lineProgram = CreateProgram(LineVertex, LineFragment);
    private readonly Dictionary<Mesh, GpuMesh> _meshes = new(ReferenceEqualityComparer.Instance);
    private readonly GpuLines _grid = new(), _box = new();
    private readonly Dictionary<MarkStyle, GpuLines> _marks = Enum.GetValues<MarkStyle>().ToDictionary(s => s, _ => new GpuLines());
    private IReadOnlyList<SceneModel> _models = [];

    public void SetVolume(BuildVolume v)
    {
        var grid = new List<Vec3>();
        for (double x = 0; x <= v.X; x += 10)
        {
            grid.AddRange([new Vec3(x, 0, 0), new Vec3(x, v.Y, 0)]);
        }

        for (double y = 0; y <= v.Y; y += 10)
        {
            grid.AddRange([new Vec3(0, y, 0), new Vec3(v.X, y, 0)]);
        }

        Vec3[] floor = [new(0, 0, 0), new(v.X, 0, 0), new(v.X, v.Y, 0), new(0, v.Y, 0)];
        var box = new List<Vec3>();
        for (int i = 0; i < 4; i++)
        {
            Vec3 a = floor[i], b = floor[(i + 1) % 4], up = new(0, 0, v.Z);
            box.AddRange([a, b, a + up, b + up, a, a + up]);
        }

        _grid.Upload(grid);
        _box.Upload(box);
    }

    public void SetModels(IReadOnlyList<SceneModel> models)
    {
        _models = models;
        foreach (var stale in _meshes.Keys.Except(models.Select(m => m.Mesh), ReferenceEqualityComparer.Instance).Cast<Mesh>().ToList())
        {
            _meshes.Remove(stale, out var gpu);
            gpu!.Dispose();
        }

        foreach (var model in models)
        {
            if (!_meshes.ContainsKey(model.Mesh))
            {
                _meshes.Add(model.Mesh, new GpuMesh(model.Mesh));
            }
        }
    }

    public void SetMarks(IReadOnlyList<SceneMark> marks)
    {
        foreach (var (style, lines) in _marks)
        {
            lines.Upload([.. marks.Where(m => m.Style == style).SelectMany(m => m.Points.Zip(m.Points.Skip(1)).SelectMany(p => new[] { p.First, p.Second }))]);
        }
    }

    public void Draw(OrbitCamera camera, Size size)
    {
        GL.Viewport(0, 0, size.Width, size.Height);
        GL.ClearColor(Theme.Canvas);
        GL.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
        GL.Enable(EnableCap.DepthTest);
        GL.Enable(EnableCap.ProgramPointSize);
        float[] matrix = camera.ViewProjection(size.Width, size.Height);

        GL.UseProgram(_lineProgram);
        GL.UniformMatrix4(GL.GetUniformLocation(_lineProgram, "transform"), 1, false, matrix);
        DrawLines(_grid, Theme.Grid, size, thickness: 0);
        DrawLines(_box, Theme.BedEdge, size, thickness: 0);

        GL.UseProgram(_meshProgram);
        GL.UniformMatrix4(GL.GetUniformLocation(_meshProgram, "transform"), 1, false, matrix);
        var eye = camera.Position;
        GL.Uniform3(GL.GetUniformLocation(_meshProgram, "eye"), (float)eye.X, (float)eye.Y, (float)eye.Z);
        foreach (var model in _models)
        {
            var color = model.IsSelected ? Color.FromArgb(70, 150, 190) : Color.FromArgb(185, 190, 188);
            GL.Uniform3(GL.GetUniformLocation(_meshProgram, "color"), color.R / 255f, color.G / 255f, color.B / 255f);
            _meshes[model.Mesh].Draw();
        }

        // 標示不受遮擋，背面或內部的問題也看得到。
        GL.UseProgram(_lineProgram);
        GL.Disable(EnableCap.DepthTest);
        DrawLines(_marks[MarkStyle.Fixed], Theme.Ok, size, thickness: 0);
        DrawLines(_marks[MarkStyle.NotFixed], Color.Red, size, thickness: 1);
        DrawLines(_marks[MarkStyle.Active], Color.Red, size, thickness: 2, points: true);
    }

    public void Dispose()
    {
        foreach (var mesh in _meshes.Values)
        {
            mesh.Dispose();
        }

        foreach (var lines in _marks.Values.Append(_grid).Append(_box))
        {
            lines.Dispose();
        }

        GL.DeleteProgram(_meshProgram);
        GL.DeleteProgram(_lineProgram);
    }

    private void DrawLines(GpuLines lines, Color color, Size size, int thickness, bool points = false)
    {
        GL.Uniform4(GL.GetUniformLocation(_lineProgram, "color"), color.R / 255f, color.G / 255f, color.B / 255f, 1f);
        int shift = GL.GetUniformLocation(_lineProgram, "shift");
        for (int dx = -thickness; dx <= thickness; dx++)
        {
            for (int dy = -thickness; dy <= thickness; dy++)
            {
                GL.Uniform2(shift, 2f * dx / size.Width, 2f * dy / size.Height);
                lines.Draw(PrimitiveType.Lines);
            }
        }

        if (points)
        {
            GL.Uniform2(shift, 0f, 0f);
            lines.Draw(PrimitiveType.Points);
        }
    }

    private static int CreateProgram(string vertex, string fragment)
    {
        int program = GL.CreateProgram();
        int[] shaders = [Compile(ShaderType.VertexShader, vertex), Compile(ShaderType.FragmentShader, fragment)];
        foreach (int shader in shaders)
        {
            GL.AttachShader(program, shader);
        }

        GL.LinkProgram(program);
        GL.GetProgram(program, GetProgramParameterName.LinkStatus, out int linked);
        if (linked == 0)
        {
            throw new InvalidOperationException($"著色器連結失敗：{GL.GetProgramInfoLog(program)}");
        }

        foreach (int shader in shaders)
        {
            GL.DeleteShader(shader);
        }

        return program;
    }

    private static int Compile(ShaderType type, string source)
    {
        int shader = GL.CreateShader(type);
        GL.ShaderSource(shader, source);
        GL.CompileShader(shader);
        GL.GetShader(shader, ShaderParameter.CompileStatus, out int compiled);
        return compiled != 0 ? shader : throw new InvalidOperationException($"著色器編譯失敗：{GL.GetShaderInfoLog(shader)}");
    }

    private static float[] ToFloats(IReadOnlyList<Vec3> points)
    {
        var data = new float[points.Count * 3];
        for (int i = 0; i < points.Count; i++)
        {
            (data[3 * i], data[3 * i + 1], data[3 * i + 2]) = ((float)points[i].X, (float)points[i].Y, (float)points[i].Z);
        }

        return data;
    }

    private static int CreateVertexArray(int buffer)
    {
        int array = GL.GenVertexArray();
        GL.BindVertexArray(array);
        GL.BindBuffer(BufferTarget.ArrayBuffer, buffer);
        GL.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, 3 * sizeof(float), 0);
        GL.EnableVertexAttribArray(0);
        return array;
    }

    private sealed class GpuMesh : IDisposable
    {
        private readonly int _array, _vertices = GL.GenBuffer(), _indices = GL.GenBuffer(), _count;

        public GpuMesh(Mesh mesh)
        {
            _array = CreateVertexArray(_vertices);
            float[] positions = ToFloats(mesh.Vertices);
            GL.BufferData(BufferTarget.ArrayBuffer, positions.Length * sizeof(float), positions, BufferUsageHint.StaticDraw);
            int[] indices = MemoryMarshal.Cast<Triangle, int>(mesh.Triangles).ToArray();
            GL.BindBuffer(BufferTarget.ElementArrayBuffer, _indices);
            GL.BufferData(BufferTarget.ElementArrayBuffer, indices.Length * sizeof(int), indices, BufferUsageHint.StaticDraw);
            _count = indices.Length;
        }

        public void Draw()
        {
            GL.BindVertexArray(_array);
            GL.DrawElements(PrimitiveType.Triangles, _count, DrawElementsType.UnsignedInt, 0);
        }

        public void Dispose()
        {
            GL.DeleteVertexArray(_array);
            GL.DeleteBuffer(_vertices);
            GL.DeleteBuffer(_indices);
        }
    }

    private sealed class GpuLines : IDisposable
    {
        private readonly int _array, _buffer = GL.GenBuffer();
        private int _count;

        public GpuLines() => _array = CreateVertexArray(_buffer);

        public void Upload(IReadOnlyList<Vec3> points)
        {
            float[] positions = ToFloats(points);
            GL.BindBuffer(BufferTarget.ArrayBuffer, _buffer);
            GL.BufferData(BufferTarget.ArrayBuffer, positions.Length * sizeof(float), positions, BufferUsageHint.DynamicDraw);
            _count = points.Count;
        }

        public void Draw(PrimitiveType type)
        {
            if (_count > 0)
            {
                GL.BindVertexArray(_array);
                GL.DrawArrays(type, 0, _count);
            }
        }

        public void Dispose()
        {
            GL.DeleteVertexArray(_array);
            GL.DeleteBuffer(_buffer);
        }
    }
}
