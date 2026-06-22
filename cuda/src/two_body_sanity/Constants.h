#ifndef CONSTANTS_H_
#define CONSTANTS_H_

#define WIDTH 64
#define HEIGHT 64
#define NUM_BODIES 2
#define PI 3.14159265358979323846
#define TO_METERS 1.0
#define SYSTEM_SIZE 2.0
#define SYSTEM_THICKNESS 0.0
#define INNER_BOUND 0.1
#define SOFTENING 0.01
#define SOLAR_MASS 1.0
#define BINARY_SEPARATION 1.0
#define EXTRA_MASS 0.0
#define G 1.0
#define RENDER_SCALE 1.0
#define MAX_VEL_COLOR 1.0
#define MIN_VEL_COLOR 0.0
#define PARTICLE_BRIGHTNESS 0.35
#define PARTICLE_SHARPNESS 1.0
#define DOT_SIZE 4
#define TIME_STEP 0.001
#define STEP_COUNT 100
#define RENDER_INTERVAL 1000
#define DEBUG_INFO true
#define BLOCK_SIZE NUM_BODIES

struct vec3 { float x, y, z; };
struct body { vec3 position, velocity; float mass; };
struct color { float r, g, b; };

#endif
