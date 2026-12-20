export function presentRgba(canvas, width, height, rgbaBytes) {
  if (!canvas || !rgbaBytes || width <= 0 || height <= 0) return;
  if (canvas.width !== width || canvas.height !== height) {
    canvas.width = width;
    canvas.height = height;
  }
  const ctx = canvas.getContext("2d");
  if (!ctx) return;

  const expectedLen = width * height * 4;
  if (rgbaBytes.byteLength < expectedLen) return;

  const clamped = new Uint8ClampedArray(
    rgbaBytes.buffer,
    rgbaBytes.byteOffset,
    expectedLen
  );
  const imageData = new ImageData(clamped, width, height);
  ctx.putImageData(imageData, 0, 0);
}

export function clearCanvas(canvas) {
  if (!canvas) return;
  const ctx = canvas.getContext("2d");
  if (!ctx) return;
  ctx.clearRect(0, 0, canvas.width, canvas.height);
}
