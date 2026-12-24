# Bakery Glim Preview

This was something that should've been included in Bakery. Best for VRChat worlds. Uses [Glim](https://github.com/z3y/glim) to do the rendering.

You need Bakery already in your project. You don't need to install Glim, the part that does the rendering is included. This isn't related to the paid Bakery add-on.

This is an early version, so try it on a copy first.

## Installing

Needs Windows, Unity 2022.3+ and [Git](https://git-scm.com/downloads) (Unity uses it to download the package).

Package Manager > + > Add package from git URL, then paste the link to this repo with `.git` on the end.

If `Bakery > Glim Preview` doesn't show up, check the Console for red errors.

## Using it

Open `Bakery > Glim Preview` and click **Open Preview**. You can move lights and change their settings while it's open. Glowing materials light the scene too, as long as the object is static and the material's emission is set to Baked, same as in Bakery. If textures look pixelated or the image is grainy, turn up **Quality**. Setting **Resolution** above 1 smooths jagged edges. Both make it slower.

- **Compare** slides the preview away so you can see your last bake next to it.
- **Show** turns off textures, lights, the sky or glowing materials, to see what each one adds.
- **Save Picture** saves the preview as a PNG.

Cookie, cubemap and IES lights work too. IES lights are close but not exact.

Click **Close Preview** or press Escape when you're done, then bake in Bakery like normal.

If something looks wrong, close the scene without saving and open an issue with whatever is in the Console.

## License

MIT. Glim's licenses are in the `ThirdParty` folder.
