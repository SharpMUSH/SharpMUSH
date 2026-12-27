// The solids the 3D view is built of, each one buffer of corners drawn many times over.

export function program(gl, vertex, fragment) {
	const made = gl.createProgram();
	for (const [type, source] of [[gl.VERTEX_SHADER, vertex], [gl.FRAGMENT_SHADER, fragment]]) {
		const shader = gl.createShader(type);
		gl.shaderSource(shader, source);
		gl.compileShader(shader);
		if (!gl.getShaderParameter(shader, gl.COMPILE_STATUS) && !gl.isContextLost()) throw new Error(gl.getShaderInfoLog(shader));
		gl.attachShader(made, shader);
	}
	gl.linkProgram(made);
	const uniforms = Array.from({ length: gl.getProgramParameter(made, gl.ACTIVE_UNIFORMS) ?? 0 }, (_, at) => gl.getActiveUniform(made, at).name.replace('[0]', ''));
	return Object.fromEntries([['program', made], ...uniforms.map(name => [name, gl.getUniformLocation(made, name)])]);
}

/**
 * A prism one cell across and one high, its corners given in turn. Each point is a position, a normal, how near the rim
 * it is, and for the top the way to the side it belongs to, as long as that side is far.
 */
export function prism(corners) {
	const out = [];
	const push = (x, y, z, nx, ny, nz, rim, sx = 0, sz = 0) => out.push(x, y, z, nx, ny, nz, rim, sx, sz, 0, 0);
	corners.forEach(([ax, az], i) => {
		const [bx, bz] = corners[(i + 1) % corners.length];
		const [mx, mz] = [(ax + bx) / 2, (az + bz) / 2], length = Math.hypot(mx, mz);
		push(0, 1, 0, 0, 1, 0, 0, mx, mz); push(bx, 1, bz, 0, 1, 0, 1, mx, mz); push(ax, 1, az, 0, 1, 0, 1, mx, mz);
		const [nx, nz] = [mx / length, mz / length];
		push(ax, 0, az, nx, 0, nz, 0); push(ax, 1, az, nx, 0, nz, 0); push(bx, 1, bz, nx, 0, nz, 0);
		push(ax, 0, az, nx, 0, nz, 0); push(bx, 1, bz, nx, 0, nz, 0); push(bx, 0, bz, nx, 0, nz, 0);
	});
	return new Float32Array(out);
}

/** The top of such a prism alone, on the ground. */
export const lid = corners => new Float32Array(corners.flatMap(([ax, az], i) => {
	const [bx, bz] = corners[(i + 1) % corners.length];
	return [[0, 0], [bx, bz], [ax, az]].flatMap(([x, z]) => [x, 0, z, 0, 1, 0, 0, 0, 0, 0, 0]);
}));

/** How round the corners of a room or a graph's place are, as its shader draws them. */
export const roundness = (w, d) => Math.min(0.1, 0.25 * Math.min(w, d));

/** A box whose corners are round: each point says which corner it belongs to and which way it lies from its middle. */
export function rounded(steps) {
	const out = [], rim = [];
	[[1, 1], [-1, 1], [-1, -1], [1, -1]].forEach(([x, z], corner) => {
		for (let i = 0; i <= steps; i++) {
			const angle = (corner + i / steps) * Math.PI / 2;
			rim.push([x / 2, z / 2, Math.cos(angle), Math.sin(angle)]);
		}
	});
	// A rim over 1 makes the shader measure the edge itself, round corners and all.
	const push = ([x, z, bx, bz], y, top) => out.push(x, y, z, top ? 0 : bx, top ? 1 : 0, top ? 0 : bz, top ? 2 : 0, 1, 1, bx, bz);
	rim.forEach((a, i) => {
		const b = rim[(i + 1) % rim.length];
		push([0, 0, 0, 0], 1, true); push(b, 1, true); push(a, 1, true);
		push(a, 0); push(a, 1); push(b, 1);
		push(a, 0); push(b, 1); push(b, 0);
	});
	return new Float32Array(out);
}

/** A round bar one long and one thick, with its ends closed. Its corners go round the same way seen from outside, so the far side can be left out. */
export function tube(count) {
	const out = [], push = (x, way, n) => out.push(x, 0.5 + way[0] / 2, way[1] / 2, ...n, 0, 0, 0, 0, 0);
	for (let i = 0; i < count; i++) {
		const [a, b] = [i, i + 1].map(k => [Math.cos(k * 2 * Math.PI / count), Math.sin(k * 2 * Math.PI / count)]);
		[a, b, a, a, b, b].forEach((way, i) => push(i === 0 || i === 3 || i === 4 ? -0.5 : 0.5, way, [0, ...way]));
		[[[0, 0], b, a], [[0, 0], a, b]].forEach((ways, end) => { for (const way of ways) push(end - 0.5, way, [2 * end - 1, 0, 0]); });
	}
	return new Float32Array(out);
}

export const corners = (count, radius, turn) =>
	Array.from({ length: count }, (_, i) => {
		const angle = turn + i * 2 * Math.PI / count;
		return [radius * Math.cos(angle), radius * Math.sin(angle)];
	});

export const BOX = [[-0.5, -0.5], [0.5, -0.5], [0.5, 0.5], [-0.5, 0.5]];
export const outline = kind => kind === 'hex' ? corners(6, 0.5, 0) : kind === 'pointy-hex' ? corners(6, 0.5, Math.PI / 6) : BOX;

/** A shape's own corners, and an array that draws it once with nothing beside them. */
export function shape(gl, data) {
	const buffer = gl.createBuffer(), bare = gl.createVertexArray();
	gl.bindBuffer(gl.ARRAY_BUFFER, buffer);
	gl.bufferData(gl.ARRAY_BUFFER, data, gl.STATIC_DRAW);
	const made = { buffer, count: data.length / 11, bare };
	gl.bindVertexArray(bare);
	shapeAttributes(gl, made);
	return made;
}

function shapeAttributes(gl, { buffer }) {
	gl.bindBuffer(gl.ARRAY_BUFFER, buffer);
	for (const [slot, size, offset] of [[0, 3, 0], [1, 3, 12], [2, 1, 24], [6, 2, 28], [7, 2, 36]]) {
		gl.enableVertexAttribArray(slot);
		gl.vertexAttribPointer(slot, size, gl.FLOAT, false, 44, offset);
	}
}

/** Copies of one shape. Each copy has twelve numbers, read by the shader as three groups of four, and then `more` numbers in groups of up to four. */
export function instances(gl, of, data, before, more = 0) {
	const each = 12 + more;
	const array = before?.array ?? gl.createVertexArray(), buffer = before?.buffer ?? gl.createBuffer();
	gl.bindVertexArray(array);
	shapeAttributes(gl, of);
	gl.bindBuffer(gl.ARRAY_BUFFER, buffer);
	gl.bufferData(gl.ARRAY_BUFFER, new Float32Array(data), gl.DYNAMIC_DRAW);
	for (let group = 0; group < 3; group++) {
		gl.enableVertexAttribArray(3 + group);
		gl.vertexAttribDivisor(3 + group, 1);
	}
	startAt(gl, each, 0);
	for (let at = 0; at < more; at += 4) {
		const place = 8 + at / 4;
		gl.enableVertexAttribArray(place);
		gl.vertexAttribPointer(place, Math.min(4, more - at), gl.FLOAT, false, each * 4, 48 + at * 4);
		gl.vertexAttribDivisor(place, 1);
	}
	gl.bindVertexArray(null);
	return { array, buffer, count: of.count, many: data.length / each };
}

/** Has the copies in the bound buffer read from one of them on. */
function startAt(gl, each, from) {
	for (let group = 0; group < 3; group++) gl.vertexAttribPointer(3 + group, 4, gl.FLOAT, false, each * 4, from * each * 4 + group * 16);
}

/** Draws some of the copies `instances` made, with their array bound: `many` of them, from the one numbered `from`. */
export function paintSome(gl, { buffer, count }, from, many) {
	if (many === 0) return;
	gl.bindBuffer(gl.ARRAY_BUFFER, buffer);
	startAt(gl, 12, from);
	gl.drawArraysInstanced(gl.TRIANGLES, 0, count, many);
}

/**
 * Triangles that are drawn once, as `instances` that keep one buffer for them and one for the copy. `points` are where their corners are, three
 * numbers for each.
 */
export function surface(gl, points, before) {
	const data = new Float32Array(points.length / 3 * 11);
	for (let i = 0; i < points.length; i += 3) data.set(points.slice(i, i + 3), i / 3 * 11);
	const buffer = before?.corners ?? gl.createBuffer();
	gl.bindBuffer(gl.ARRAY_BUFFER, buffer);
	gl.bufferData(gl.ARRAY_BUFFER, data, gl.DYNAMIC_DRAW);
	return { ...instances(gl, { buffer, count: points.length / 3 }, [0, 0, 0, 0, 1, 1, 1, 0, 0, 0, 0, 0], before), corners: buffer };
}
