// Entry for the tree-shaken Three.js build used by the homepage exercise viewer.
// Rebuild: see PTScheduler.Tests/exercise-motion.md ("Three.js build").
export {
    WebGLRenderer, Scene, PerspectiveCamera, Group, Mesh, InstancedMesh, Points,
    BufferGeometry, BufferAttribute, SphereGeometry, PlaneGeometry, RingGeometry, CircleGeometry,
    MeshPhysicalMaterial, MeshStandardMaterial, MeshDepthMaterial, MeshBasicMaterial, ShaderMaterial,
    DirectionalLight, HemisphereLight, PMREMGenerator, Color, Matrix4, Vector2, Vector3, CanvasTexture,
    PCFShadowMap, NeutralToneMapping, RGBADepthPacking, AdditiveBlending, BackSide, DynamicDrawUsage
} from 'three';
export { EffectComposer } from 'three/addons/postprocessing/EffectComposer.js';
export { RenderPass } from 'three/addons/postprocessing/RenderPass.js';
export { UnrealBloomPass } from 'three/addons/postprocessing/UnrealBloomPass.js';
export { OutputPass } from 'three/addons/postprocessing/OutputPass.js';
export { ShaderPass } from 'three/addons/postprocessing/ShaderPass.js';
export { RoomEnvironment } from 'three/addons/environments/RoomEnvironment.js';
