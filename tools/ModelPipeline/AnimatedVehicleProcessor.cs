using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System.ComponentModel;
using Microsoft.Xna.Framework.Content.Pipeline;
using Microsoft.Xna.Framework.Content.Pipeline.Processors;
using Microsoft.Xna.Framework.Content.Pipeline.Graphics;
using Xclna.Xna.Animation.Content;


namespace VehiclePipeline
{
    /// <summary>
    /// 
    ///Subclasses the AnimatedModelProcessor from the Animation Component Pipeline project!
    /// </summary>
    [ContentProcessor(DisplayName = "Model - Animated Vehicle")]
    public class AnimatedVehicleProcessor : AnimatedModelProcessor //ContentProcessor<TInput, TOutput>
    {
        List<Vector3> vertices = new List<Vector3>();

        private string environmentMap = "landscapeSquare.png";
        [DisplayName("Environment Map")]
        [DefaultValue("landscapeSquare.png")]
        [Description("The environment map applied to the model. Please make it power of 2.")]
        public string EnvironmentMap
        {
            get { return environmentMap; }
            set { environmentMap = value; }
        }


        private string dirtMap = "";
        [DisplayName("Dirt map")]        
        [Description("The dirt map applied to the model. Please make it power of 2.")]
        public string DirtMap
        {
            get { return dirtMap; }
            set { dirtMap = value; }
        }


        // NEW: explicit per-base-texture maps keep unrelated UV layouts independent.
        [DisplayName("Dirt maps by base texture")]
        [DefaultValue("")]
        [Description("Base texture filename,dirt map path pairs separated by |. Unlisted textures have no dirt map.")]
        public string DirtMaps { get; set; } = "";

        private Dictionary<string, string> dirtMapsByTexture;
        private HashSet<string> usedDirtMaps;

        private string detailsMap = "";
        [DisplayName("Details map")]
        [Description("The details map applied to the model. Please make it power of 2.")]
        public string DetailsMap
        {
            get { return detailsMap; }
            set { detailsMap = value; }
        }

        // NEW: scales the specular color the importer reads, for models whose exporter writes a
        // brighter one than the studio's (Blender writes the base color, so 1,1,1 is common).
        private float specularColorScale = 1f;
        [DisplayName("Specular color scale")]
        [DefaultValue(1f)]
        [Description("Multiplies the imported specular color of every material. 1 leaves it unchanged.")]
        public float SpecularColorScale
        {
            get { return specularColorScale; }
            set { specularColorScale = value; }
        }

    /*    public override ModelContent Process(NodeContent input, ContentProcessorContext context)
        {
            // Look up the input vertex positions.
            FindVertices(input);

            // Chain to the base ModelProcessor class.
            ModelContent model = base.Process(input, context);

            // You can store any type of object in the model Tag property. This
            // sample only uses built-in types such as string, Vector3, BoundingSphere,
            // dictionaries, and arrays, which the content pipeline knows how to
            // serialize by default. We could also attach custom data types here, but
            // then we would have to provide a ContentTypeWriter and ContentTypeReader
            // implementation to tell the pipeline how to serialize our custom type.
            //
            // We are setting our model Tag to a dictionary that maps strings to
            // objects, and then storing two different kinds of custom data into that
            // dictionary. This is a useful pattern because it allows processors to
            // combine many different kinds of information inside the single Tag value.

            Dictionary<string, object> tagData = new Dictionary<string, object>();

            model.Tag = tagData;

            // Store vertex information in the tag data, as an array of Vector3.
            tagData.Add("Vertices", vertices.ToArray());

            // Also store a custom bounding sphere.
            tagData.Add("BoundingSphere", BoundingSphere.CreateFromPoints(vertices));

            return model;
        }*/

        // NEW: require explicit, valid associations; a typo must not silently produce a clean vehicle.
        public override ModelContent Process(NodeContent input, ContentProcessorContext context)
        {
            dirtMapsByTexture = new Dictionary<string, string>(StringComparer.Ordinal);
            usedDirtMaps = new HashSet<string>(StringComparer.Ordinal);
            if (!string.IsNullOrWhiteSpace(DirtMaps))
            {
                if (!string.IsNullOrWhiteSpace(DirtMap))
                    throw new InvalidContentException("DirtMap and DirtMaps cannot both be set.");

                foreach (string entry in DirtMaps.Split('|'))
                {
                    string[] pair = entry.Split(',');
                    if (pair.Length != 2 || string.IsNullOrWhiteSpace(pair[0]) || string.IsNullOrWhiteSpace(pair[1]))
                        throw new InvalidContentException("DirtMaps entries must be base texture filename,dirt map path, separated by |.");

                    string texture = pair[0].Trim();
                    string dirt = pair[1].Trim();
                    if (texture.IndexOfAny(new[] { '/', '\\' }) >= 0)
                        throw new InvalidContentException("DirtMaps keys must be base texture filenames, not paths: " + texture);
                    if (!dirtMapsByTexture.TryAdd(texture, dirt))
                        throw new InvalidContentException("Duplicate DirtMaps base texture: " + texture);
                    if (!File.Exists(Path.GetFullPath(dirt)))
                        throw new InvalidContentException("DirtMaps file not found: " + dirt);
                }
            }

            ModelContent result = base.Process(input, context);
            foreach (string texture in dirtMapsByTexture.Keys)
                if (!usedDirtMaps.Contains(texture))
                    throw new InvalidContentException("DirtMaps base texture was not used by the model: " + texture);
            return result;
        }

        protected override MaterialContent ConvertMaterial(MaterialContent material, ContentProcessorContext context)
        {
         //   System.Diagnostics.Debugger.Launch();
            context.Logger.LogImportantMessage("Unskinned material encountered: {0}", material.Name);

            OpaqueDataDictionary processorParameters = new OpaqueDataDictionary();
            processorParameters.Add("EnvironmentMap", EnvironmentMap);

            // NEW: unlisted and untextured materials stay clean in per-texture mode.
            string materialDirtMap = DirtMap;
            if (dirtMapsByTexture.Count > 0)
            {
                materialDirtMap = "";
                if (material is BasicMaterialContent basic && basic.Texture != null)
                {
                    string texture = Path.GetFileName(basic.Texture.Filename);
                    if (dirtMapsByTexture.TryGetValue(texture, out string mappedDirtMap))
                    {
                        materialDirtMap = mappedDirtMap;
                        usedDirtMaps.Add(texture);
                        context.Logger.LogImportantMessage("Dirt map for {0}: {1}", texture, materialDirtMap);
                    }
                }
            }
            processorParameters.Add("DirtMap", materialDirtMap);
            processorParameters.Add("StraightDirtMapAlpha", dirtMapsByTexture.Count > 0);
            processorParameters.Add("DetailsMap", DetailsMap);
            processorParameters.Add("SpecularColorScale", SpecularColorScale);

            //NEW:
            processorParameters.Add("GenerateMipmaps", GenerateMipmaps);
            processorParameters.Add("TextureFormat", this.TextureFormat);           
            processorParameters.Add("ResizeTexturesToPowerOfTwo", this.ResizeTexturesToPowerOfTwo);


            return context.Convert<MaterialContent, MaterialContent>(material,
                                                "VehicleMaterialProcessor",
                                                processorParameters);
        }

        /// <summary>
        /// Helper for extracting a list of all the vertex positions in a model.
        /// </summary>
    /*    void FindVertices(NodeContent node)
        {
            // Is this node a mesh?
            MeshContent mesh = node as MeshContent;

            if (mesh != null)
            {
                // Look up the absolute transform of the mesh.
                Matrix absoluteTransform = mesh.AbsoluteTransform;

                // Loop over all the pieces of geometry in the mesh.
                foreach (GeometryContent geometry in mesh.Geometry)
                {
                    // Loop over all the indices in this piece of geometry.
                    // Every group of three indices represents one triangle.
                    foreach (int index in geometry.Indices)
                    {
                        // Look up the position of this vertex.
                        Vector3 vertex = geometry.Vertices.Positions[index];

                        // Transform from local into world space.
                        vertex = Vector3.Transform(vertex, absoluteTransform);

                        // Store this vertex.
                        vertices.Add(vertex);
                    }
                }
            }

            // Recursively scan over the children of this node.
            foreach (NodeContent child in node.Children)
            {
                FindVertices(child);
            }
        }
     * */
    }
}