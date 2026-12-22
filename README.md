# Bakery Glim Preview

See your Bakery lighting in the Scene view before you bake it. Uses [Glim](https://github.com/z3y/glim) to do the rendering.

You need Bakery and Glim already in your project. This isn't made by the Bakery or Glim devs, and it's not the paid RTPreview add-on.

**This is an early version and hasn't been tested in a real Unity project yet. Try it on a copy of your project first.**

## Installing

Needs Unity 2022.3+, Built-in or URP, and Glim 0.15.2+.

Package Manager > + > Add package from git URL, then paste the link to this repo with `.git` on the end.

If `Bakery > Glim Preview` doesn't show up, your Glim is probably missing or too old.

## Using it

Open `Bakery > Glim Preview` and click **Open Preview**. Move your lights around and change their settings, and the Scene view updates as you go. Click **Close Preview** or press Escape when you're done, then bake in Bakery like normal.

The first time you open it in a scene, it might ask to add a Glim Lightmapper object. That's just where Glim keeps its settings.

Moving objects, editing materials, or changing the sky or a mesh light restarts the preview after a moment. You can turn that off with **Auto refresh** and hit **Refresh** yourself.

## What doesn't match Bakery

It's Glim drawing the picture, so it'll be close but not exact.

- IES and cubemap point lights show up as normal point lights
- Cookies are approximate
- Sky cubemaps show, but rotating the Sky Light does nothing
- Mixing physical and non-physical falloff in one scene doesn't work, it picks whichever you use more
- Bitmasks, indirect intensity, indirect boost, backface GI and falloff min size are ignored
- Only the active scene is previewed
- No HDRP

## Will it mess up my scene?

It's not supposed to. It never touches Bakery's or Glim's files. Glim does change a few things in the scene when a preview starts (lightmap UVs, mostly), so this saves them first and puts them back right after. Unity may still show the scene as unsaved.

If something looks wrong, close the scene without saving and open an issue with whatever is in the Console.

## License

MIT
